using System.Security.Cryptography;

namespace BlueDrive.Application.Features.CloudImport;

/// <summary>What the customer enters for a provider; only its own fields are used.</summary>
/// <param name="ServiceAccountJson">Google: the key file of a service account.</param>
/// <param name="AdminEmail">Google and Dropbox: an administrator, to list shared drives and team folders. Google: null without domain-wide delegation, for folders shared with the service account.</param>
/// <param name="ClientId">Dropbox: app key; Box: client id.</param>
/// <param name="ClientSecret">Dropbox: app secret; Box: client secret.</param>
/// <param name="RefreshToken">Dropbox: refresh token of the team app.</param>
/// <param name="EnterpriseId">Box.</param>
public sealed record CloudCredential(string? ServiceAccountJson = null, string? AdminEmail = null, string? ClientId = null, string? ClientSecret = null,
    string? RefreshToken = null, string? EnterpriseId = null);

/// <summary>A shared drive (Google) or team folder (Dropbox).</summary>
public sealed record CloudSharedDrive(string Id, string Name);

/// <summary>One tree at the source: a person's files, or a shared drive.</summary>
public sealed record CloudDrive(string Id, bool Shared, string Name);

/// <summary>A folder or file at the source.</summary>
/// <param name="ParentId">Null at the top.</param>
/// <param name="Size">Null when known only after the export (Google documents).</param>
/// <param name="Hash">Of the content, in the provider's own way (<see cref="CloudHash"/>); null when it gives none.</param>
/// <param name="ExportAs">Google document: the Office type it is exported to.</param>
/// <param name="Skip">Why it cannot be moved (a form, a shortcut…); null when it can.</param>
/// <param name="SharedFolderId">Dropbox: the folder is shared, and everyone in it sees the same one.</param>
/// <param name="Sharing">Who else has access, when the listing already says so.</param>
/// <param name="AskSharing">It has sharing of its own that <see cref="ICloudReader.SharingAsync"/> tells.</param>
/// <param name="Version">Id of an older version, to open that one.</param>
public sealed record CloudEntry(string Id, string? ParentId, string Name, bool IsFolder, long? Size, string Tag, DateTime? Modified, DateTime? Created, string? Hash,
    string? ExportAs = null, string? Skip = null, string? SharedFolderId = null, CloudSharing? Sharing = null, bool AskSharing = false, string? Version = null);

/// <summary>In order: each may do what the ones before it may. Preview is seeing without downloading.</summary>
public enum CloudRole { Preview, View, Comment, Edit }

/// <summary>A person (by address) or a group (by name) with access at the source.</summary>
public sealed record CloudGrant(string Email, string Name, bool Group, CloudRole Role, DateTime? Expires = null);

/// <param name="Grants">May repeat what the parent folder already gives.</param>
/// <param name="Links">There is also a link, or access for everybody in the company.</param>
/// <param name="Alone">It does not take over the access of its parent.</param>
public sealed record CloudSharing(IReadOnlyList<CloudGrant> Grants, bool Links, bool Alone = false);

public sealed record CloudVersion(string Id, DateTime? Modified, long? Size, string? Hash);

/// <summary>A refused or failed call; the message is for the administrator.</summary>
public sealed class CloudStorageException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

/// <summary>A signed-in reader of one connection, for one check or one run.</summary>
public interface ICloudReader : IDisposable
{
    CloudHashKind Hash { get; }
    /// <summary>Signs in and reads something small; throws <see cref="CloudStorageException"/>.</summary>
    Task CheckAsync(CancellationToken ct);
    Task<IReadOnlyList<CloudSharedDrive>> SharedDrivesAsync(CancellationToken ct);
    /// <summary>A person's files by address; null when the source has no such person.</summary>
    Task<CloudDrive?> PersonAsync(string email, CancellationToken ct);
    /// <summary>Everything in the drive, in any order. A person's files are those they own: what others share comes with its owner.</summary>
    IAsyncEnumerable<CloudEntry> ListAsync(CloudDrive drive, CancellationToken ct);
    /// <summary>The content from a byte on (0 for an export). The stream may start earlier only by failing.</summary>
    Task<Stream> OpenAsync(CloudDrive drive, CloudEntry file, long from, CancellationToken ct);
    /// <summary>For an entry with <see cref="CloudEntry.AskSharing"/>.</summary>
    Task<CloudSharing> SharingAsync(CloudDrive drive, CloudEntry entry, CancellationToken ct);
    /// <summary>Older versions that can be downloaded, newest first, without the current one.</summary>
    Task<IReadOnlyList<CloudVersion>> VersionsAsync(CloudDrive drive, CloudEntry file, int max, CancellationToken ct);
}

public interface ICloudStorage
{
    ICloudReader Open(string provider, CloudCredential credential);
}

public enum CloudHashKind { Md5, Sha1, DropboxBlocks }

/// <summary>The content hash each provider gives, computed while the bytes pass.</summary>
public sealed class CloudHash(CloudHashKind kind) : IDisposable
{
    private const int Block = 4 * 1024 * 1024;
    private readonly IncrementalHash _all = IncrementalHash.CreateHash(kind switch { CloudHashKind.Md5 => HashAlgorithmName.MD5, CloudHashKind.Sha1 => HashAlgorithmName.SHA1, _ => HashAlgorithmName.SHA256 });
    private readonly IncrementalHash? _block = kind == CloudHashKind.DropboxBlocks ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
    private int _inBlock;

    public void Append(ReadOnlySpan<byte> bytes)
    {
        if (_block is null)
        {
            _all.AppendData(bytes);
            return;
        }
        while (bytes.Length > 0)
        {
            var n = Math.Min(bytes.Length, Block - _inBlock);
            _block.AppendData(bytes[..n]);
            bytes = bytes[n..];
            if ((_inBlock += n) == Block) EndBlock();
        }
    }

    private void EndBlock()
    {
        _all.AppendData(_block!.GetHashAndReset());
        _inBlock = 0;
    }

    /// <summary>Lower-case hex.</summary>
    public string Finish()
    {
        if (_inBlock > 0) EndBlock();
        return Convert.ToHexStringLower(_all.GetHashAndReset());
    }

    public void Dispose()
    {
        _all.Dispose();
        _block?.Dispose();
    }
}

/// <summary>A file at the source as a forward-only stream: a dropped connection continues from the byte reached; the bytes are hashed.</summary>
public sealed class CloudDownload(ICloudReader reader, CloudDrive drive, CloudEntry file) : Stream
{
    private const int Attempts = 4;
    private readonly CloudHash _hash = new(reader.Hash);
    private Stream? _current;
    private long _position;
    private int _failures;

    public string Hash => _hash.Finish();
    /// <summary>An export cannot be continued: its bytes may differ the next time.</summary>
    private bool CanContinue => file.ExportAs is null;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _position; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (buffer.Length == 0 || file.Size is { } size && _position >= size) return 0;
        while (true)
        {
            try
            {
                _current ??= await reader.OpenAsync(drive, file, _position, ct);
                var n = await _current.ReadAsync(buffer, ct);
                if (n == 0 && file.Size is not null) throw new IOException("Kết nối tải tệp bị đóng giữa chừng.");
                _hash.Append(buffer.Span[..n]);
                _position += n;
                if (n > 0) _failures = 0;
                return n;
            }
            catch (Exception e) when (e is IOException or HttpRequestException && !ct.IsCancellationRequested && ++_failures < Attempts && (CanContinue || _position == 0))
            {
                if (_current is not null) await _current.DisposeAsync();
                _current = null;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _current?.Dispose();
            _hash.Dispose();
        }
        base.Dispose(disposing);
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

namespace BlueDrive.Application.Features.M365;

/// <summary>
/// The content of a OneDrive/SharePoint file as a forward-only stream fetched in ranges (spec 3, step 4): each range comes from the short-lived
/// download URL; a range that fails (dropped connection, URL expired) is asked again from a fresh URL, from the byte it stopped at. The bytes
/// that pass are hashed with QuickXorHash, compared with Graph's afterwards.
/// </summary>
public sealed class M365Download(IM365Graph graph, M365Session session, Func<CancellationToken, Task<Uri>> freshUrl, long size, int chunkBytes = M365Download.Chunk)
    : Stream
{
    public const int Chunk = 10 * 1024 * 1024;
    private const int AttemptsPerRange = 4;
    private readonly QuickXorHash _hash = new();
    private Uri? _url;
    private Stream? _current;
    private long _position;
    private long _rangeEnd = -1;

    public string QuickXorHash => _hash.FinishBase64();
    /// <summary>Ranges asked again after a failure.</summary>
    public int Retries { get; private set; }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => size;
    public override long Position { get => _position; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (_position >= size || buffer.Length == 0) return 0;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (_current is null || _position > _rangeEnd) await OpenRangeAsync(ct);
                var want = (int)Math.Min(buffer.Length, _rangeEnd - _position + 1);
                var n = await _current!.ReadAsync(buffer[..want], ct);
                if (n == 0) throw new IOException("Kết nối tải tệp bị đóng giữa chừng.");
                _hash.Append(buffer.Span[..n]);
                _position += n;
                if (_position > _rangeEnd) await CloseRangeAsync();
                return n;
            }
            catch (Exception e) when (attempt < AttemptsPerRange && !ct.IsCancellationRequested && e is IOException or HttpRequestException or M365GraphException)
            {
                // From the byte reached, with a new URL (the old one may have expired).
                Retries++;
                await CloseRangeAsync();
                _url = null;
            }
        }
    }

    private async Task OpenRangeAsync(CancellationToken ct)
    {
        await CloseRangeAsync();
        _url ??= await freshUrl(ct);
        _rangeEnd = Math.Min(size - 1, _position + chunkBytes - 1);
        _current = await graph.DownloadRangeAsync(session, _url, _position, _rangeEnd, ct);
    }

    private async Task CloseRangeAsync()
    {
        if (_current is not null) await _current.DisposeAsync();
        _current = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _current?.Dispose();
        base.Dispose(disposing);
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

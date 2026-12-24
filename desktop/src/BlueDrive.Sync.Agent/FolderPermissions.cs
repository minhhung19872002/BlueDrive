using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using BlueDrive.Sync.Client;
using BlueDrive.Sync.Core;

namespace BlueDrive.Sync.Agent;

public enum SourceRole { Denied, Read, Edit }

/// <summary>Who may do what with a folder or file at the source, by account name ("CTY\lan", "CTY\KeToan"); built-in system accounts left out.</summary>
public sealed class SourceAccess : Dictionary<string, SourceRole>
{
    public SourceAccess() : base(StringComparer.OrdinalIgnoreCase) { }

    public bool Same(SourceAccess o) => Count == o.Count && this.All(a => o.TryGetValue(a.Key, out var r) && r == a.Value);

    /// <summary>What <paramref name="parent"/> allows is all still allowed: this only adds to it.</summary>
    public bool Extends(SourceAccess parent) => parent.All(p => TryGetValue(p.Key, out var r) && (p.Value == SourceRole.Denied ? r == SourceRole.Denied : r >= p.Value))
        && this.All(a => a.Value != SourceRole.Denied || parent.GetValueOrDefault(a.Key, SourceRole.Read) == SourceRole.Denied);
}

/// <summary>Reads NTFS permissions, of this computer or a file server.</summary>
[SupportedOSPlatform("windows")]
public static class NtfsPermissions
{
    private const int GenericAll = 0x10000000, GenericWrite = 0x40000000, GenericRead = unchecked((int)0x80000000);

    /// <summary>Accounts every Windows server has: the system itself and the computer's administrators.</summary>
    private static readonly HashSet<string> Ignored = ["S-1-5-18", "S-1-5-19", "S-1-5-20", "S-1-5-32-544", "S-1-3-0", "S-1-3-1", "S-1-3-4", "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"];

    public static SourceAccess Read(FileSystemInfo item)
    {
        FileSystemSecurity security = item is DirectoryInfo d ? d.GetAccessControl(AccessControlSections.Access) : ((FileInfo)item).GetAccessControl(AccessControlSections.Access);
        var access = new SourceAccess();
        var readOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FileSystemAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
        {
            var sid = (SecurityIdentifier)rule.IdentityReference;
            if (Ignored.Contains(sid.Value)) continue;
            // "This folder only" lets somebody pass through, not read what is in it.
            if (item is DirectoryInfo && !rule.InheritanceFlags.HasFlag(InheritanceFlags.ObjectInherit)) continue;
            var rights = (int)rule.FileSystemRights;
            var writes = (rights & ((int)FileSystemRights.WriteData | GenericAll | GenericWrite)) != 0;
            var reads = (rights & ((int)FileSystemRights.ReadData | GenericAll | GenericRead)) != 0;
            if (rule.AccessControlType == AccessControlType.Deny)
            {
                // A refusal to read refuses everything; one to write alone leaves reading.
                if (reads) access[Name(sid)] = SourceRole.Denied;
                else if (writes) readOnly.Add(Name(sid));
                continue;
            }
            if (!reads) continue;
            var name = Name(sid);
            var role = writes ? SourceRole.Edit : SourceRole.Read;
            if (!access.TryGetValue(name, out var has) || has != SourceRole.Denied && has < role) access[name] = role;
        }
        foreach (var name in readOnly)
            if (access.GetValueOrDefault(name) == SourceRole.Edit) access[name] = SourceRole.Read;
        return access;
    }

    private static readonly Dictionary<string, string> Names = [];

    private static string Name(SecurityIdentifier sid)
    {
        lock (Names)
        {
            if (Names.TryGetValue(sid.Value, out var known)) return known;
            string name;
            try { name = ((NTAccount)sid.Translate(typeof(NTAccount))).Value; }
            // An account that was deleted, or a domain that does not answer.
            catch (SystemException) { name = sid.Value; }
            return Names[sid.Value] = name;
        }
    }
}

/// <summary>
/// Which account of the file server is whom in BlueDrive: a CSV the first check writes with every account it finds, the administrator fills in
/// (an email, or the name of a group) and the copy reads. An account left empty gets no access and is reported.
/// </summary>
public sealed class AccountMap
{
    private readonly SortedDictionary<string, string> _rows = new(StringComparer.OrdinalIgnoreCase);
    private static string Header => Tr("Tài khoản ở máy chủ tệp,Email hoặc tên nhóm trong BlueDrive");

    public static AccountMap Load(string file)
    {
        var map = new AccountMap();
        if (!File.Exists(file)) return map;
        foreach (var line in File.ReadAllLines(file).Skip(1).Where(l => l.Trim().Length > 0))
        {
            // Excel saves with the separator of the computer's region.
            var cells = Cells(line);
            if (cells[0].Length > 0) map._rows[cells[0]] = cells.Count > 1 ? cells[1] : "";
        }
        return map;
    }

    private static List<string> Cells(string line)
    {
        var separator = line.Contains('\t') ? '\t' : line.Contains(';') ? ';' : ',';
        var (cells, cell, quoted) = (new List<string>(), new StringBuilder(), false);
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"' && quoted && i + 1 < line.Length && line[i + 1] == '"') cell.Append(line[i++]);
            else if (line[i] == '"') quoted = !quoted;
            else if (line[i] == separator && !quoted) { cells.Add(cell.ToString().Trim()); cell.Clear(); }
            else cell.Append(line[i]);
        }
        cells.Add(cell.ToString().Trim());
        return cells;
    }

    public void Add(IEnumerable<string> accounts)
    {
        foreach (var a in accounts) _rows.TryAdd(a, "");
    }

    public void Save(string file)
    {
        using var w = new StreamWriter(file, false, new UTF8Encoding(true));
        w.WriteLine(Header);
        foreach (var (account, target) in _rows) w.WriteLine($"\"{account.Replace("\"", "\"\"")}\",\"{target.Replace("\"", "\"\"")}\"");
    }

    public string? this[string account] => _rows.TryGetValue(account, out var t) && t.Length > 0 ? t : null;
    public IEnumerable<string> Targets => _rows.Values.Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Gives folders and files in BlueDrive the access they have at the source where it differs from the folder above.</summary>
public sealed class FolderPermissions(BlueDriveApi api, AccountMap map, Func<FileSystemInfo, SourceAccess> read)
{
    private readonly Dictionary<string, (string Type, Guid Id)> _found = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _accounts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every account met.</summary>
    public IReadOnlyCollection<string> Accounts { get { lock (_accounts) return [.. _accounts]; } }

    public SourceAccess Read(FileSystemInfo item)
    {
        var access = read(item);
        lock (_accounts) _accounts.UnionWith(access.Keys);
        return access;
    }

    /// <summary>Everyone named in the map must exist before anything is copied.</summary>
    public async Task ResolveAsync(CancellationToken ct)
    {
        var missing = new List<string>();
        foreach (var target in map.Targets)
        {
            if (target.Contains('@'))
            {
                var user = (await api.FindUsersAsync(target, ct)).FirstOrDefault(u => string.Equals(u.Username, target, StringComparison.OrdinalIgnoreCase));
                if (user is not null) _found[target] = ("user", user.Id);
                else missing.Add(target);
                continue;
            }
            var groups = (await api.FindGroupsAsync(target, ct)).Where(g => string.Equals(NameMapper.Nfc(g.Name), NameMapper.Nfc(target), StringComparison.OrdinalIgnoreCase)).ToList();
            if (groups.Count == 1) _found[target] = ("group", groups[0].Id);
            else missing.Add(target);
        }
        if (missing.Count > 0) throw new ArgumentException(Tr($"Không tìm thấy trong BlueDrive: {string.Join(", ", missing)}. Hãy sửa tệp ghép tài khoản rồi chạy lại."));
    }

    /// <summary>What to do with an item, in words for the report; null when it has what the folder above has.</summary>
    public string? Describe(SourceAccess access, SourceAccess above)
    {
        if (access.Same(above)) return null;
        var closed = !access.Extends(above);
        var changed = access.Where(a => closed || !above.TryGetValue(a.Key, out var r) || r != a.Value).OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase).ToList();
        static string Role(SourceRole r) => r switch { SourceRole.Edit => Tr("sửa"), SourceRole.Read => "xem", _ => Tr("bị từ chối") };
        var text = closed ? Tr("Chỉ những người này: ") : Tr("Thêm: ");
        text += changed.Count == 0 ? Tr("không ai") : string.Join(", ", changed.Select(a => $"{a.Key} ({Role(a.Value)})"));
        var unknown = changed.Where(a => a.Value != SourceRole.Denied && map[a.Key] is null).Select(a => a.Key).ToList();
        return unknown.Count == 0 ? text : Tr($"{text}. Chưa ghép: {string.Join(", ", unknown)}");
    }

    public async Task ApplyAsync(string itemId, SourceAccess access, SourceAccess above, CancellationToken ct)
    {
        if (access.Same(above)) return;
        var closed = !access.Extends(above);
        if (closed) await api.StopInheritingAsync(itemId, ct);
        var give = access.Where(a => a.Value != SourceRole.Denied && (closed || !above.TryGetValue(a.Key, out var r) || r != a.Value) && map[a.Key] is not null)
            .GroupBy(a => _found[map[a.Key]!]).Select(g => (Who: g.Key, Role: g.Max(a => a.Value)));
        foreach (var level in give.GroupBy(g => g.Role))
            await api.GrantAsync(itemId, [.. level.Select(g => g.Who)], level.Key == SourceRole.Edit, ct);
    }
}

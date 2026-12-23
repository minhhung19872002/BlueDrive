using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using BlueDrive.Sync.Agent;
using FluentAssertions;

namespace BlueDrive.Sync.Tests;

/// <summary>SP-307: permissions read from a real NTFS disk.</summary>
[SupportedOSPlatform("windows")]
public sealed class NtfsPermissionsTests
{
    private static readonly SecurityIdentifier Everyone = new(WellKnownSidType.WorldSid, null), Users = new(WellKnownSidType.BuiltinUsersSid, null), Me = WindowsIdentity.GetCurrent().User!;
    private static string Name(SecurityIdentifier s) => s.Translate(typeof(NTAccount)).Value;
    private const InheritanceFlags Below = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

    private static void Set(DirectoryInfo d, params (SecurityIdentifier Who, FileSystemRights Rights, InheritanceFlags To, AccessControlType Type)[] rules)
    {
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var r in rules) acl.AddAccessRule(new FileSystemAccessRule(r.Who, r.Rights, r.To, PropagationFlags.None, r.Type));
        d.SetAccessControl(acl);
    }

    [WindowsFact]
    public void Roles_are_read_as_they_work()
    {
        var top = Directory.CreateTempSubdirectory("bd-ntfs-");
        try
        {
            Set(top, (Me, FileSystemRights.FullControl, Below, AccessControlType.Allow), (Everyone, FileSystemRights.ReadAndExecute, Below, AccessControlType.Allow));
            var sub = top.CreateSubdirectory("con");
            var above = NtfsPermissions.Read(top);
            above.Should().BeEquivalentTo(new Dictionary<string, SourceRole> { [Name(Me)] = SourceRole.Edit, [Name(Everyone)] = SourceRole.Read });
            NtfsPermissions.Read(sub).Same(above).Should().BeTrue("it inherits");

            var closed = top.CreateSubdirectory("kin");
            Set(closed, (Me, FileSystemRights.Modify, Below, AccessControlType.Allow), (Users, FileSystemRights.ReadAndExecute, InheritanceFlags.None, AccessControlType.Allow));
            var only = NtfsPermissions.Read(closed);
            only.Keys.Should().Equal([Name(Me)], "passing through the folder is not reading what is in it");
            only.Extends(above).Should().BeFalse();

            var more = top.CreateSubdirectory("them");
            var acl = more.GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.Modify, Below, PropagationFlags.None, AccessControlType.Allow));
            more.SetAccessControl(acl);
            var wider = NtfsPermissions.Read(more);
            wider[Name(Users)].Should().Be(SourceRole.Edit);
            wider.Extends(above).Should().BeTrue();

            var refused = top.CreateSubdirectory("chan");
            Set(refused, (Me, FileSystemRights.FullControl, Below, AccessControlType.Allow), (Everyone, FileSystemRights.Write, Below, AccessControlType.Deny), (Everyone, FileSystemRights.Modify, Below, AccessControlType.Allow),
                (Users, FileSystemRights.ReadData, Below, AccessControlType.Deny), (Users, FileSystemRights.Modify, Below, AccessControlType.Allow));
            var kept = NtfsPermissions.Read(refused);
            kept[Name(Everyone)].Should().Be(SourceRole.Read);
            kept[Name(Users)].Should().Be(SourceRole.Denied);
            kept.Extends(above).Should().BeFalse("somebody is refused who was not above");

            var file = new FileInfo(Path.Combine(more.FullName, "a.txt"));
            File.WriteAllText(file.FullName, "a");
            NtfsPermissions.Read(file).Same(wider).Should().BeTrue();
        }
        finally
        {
            foreach (var d in top.GetDirectories()) Set(d, (Me, FileSystemRights.FullControl, Below, AccessControlType.Allow));
            top.Delete(true);
        }
    }
}

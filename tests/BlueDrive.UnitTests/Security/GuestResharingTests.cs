using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Permissions;
using FluentAssertions;
using Xunit;

namespace BlueDrive.UnitTests.Security;

/// <summary>SharePoint "Allow guests to share items they don't own" turned off (<c>guest.can_share</c>): the restriction of the engine.</summary>
public class GuestResharingTests
{
    private static readonly Guid Guest = Guid.NewGuid();
    private static readonly SystemLevels.Level Editor = SystemLevels.All.Single(l => l.Code == "editor");
    private static readonly SystemLevels.Level Manager = SystemLevels.All.Single(l => l.Code == "hierarchy_manager");

    private static Restrictions.User User(bool noResharing) =>
        Restrictions.User.From(Guest, new HashSet<string>(Perm.DefaultRolePermissions[Perm.Roles.Guest]), [Guest], noResharing);

    [Fact]
    public void A_guest_given_a_sharing_level_shares_unless_turned_off()
    {
        var file = new Restrictions.FileFacts(Guid.NewGuid(), true);
        Restrictions.Apply(User(false), false, Editor.Permissions, AccessRight.None, file, false).Should().HaveFlag(AccessRight.ShareInternal);
        var off = Restrictions.Apply(User(true), false, Manager.Permissions, AccessRight.None, file, false);
        (off & Restrictions.User.Sharing).Should().Be(AccessRight.None);
        off.Should().HaveFlag(AccessRight.EditItems, "only sharing is taken away");
        // A folder has no author in its facts: it is never the guest's own.
        (Restrictions.Apply(User(true), false, Editor.Permissions, AccessRight.None, null, false) & Restrictions.User.Sharing).Should().Be(AccessRight.None);
    }

    [Fact]
    public void What_the_guest_created_stays_theirs_to_share()
    {
        var own = new Restrictions.FileFacts(Guest, true);
        Restrictions.Apply(User(true), false, Editor.Permissions, AccessRight.None, own, false).Should().HaveFlag(AccessRight.ShareInternal);
        Restrictions.Apply(User(true), false, AccessRights.Read, AccessRight.None, own, false).Should().NotHaveFlag(AccessRight.ShareInternal,
            "creating an item does not add sharing to the level given");
    }
}

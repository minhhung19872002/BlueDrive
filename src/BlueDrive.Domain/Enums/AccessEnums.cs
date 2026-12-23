namespace BlueDrive.Domain.Enums;

// Storage and permission model (docs/migration-permissions.md). Stored as snake_case strings like the other enums here.

public enum SpaceStatus { Active, Archived, Deleted }

public enum SecurableKind
{
    Space, Drive, Library, Folder, File, Shortcut,
    // BlueSite (docs/00-quyet-dinh-ky-thuat-bluesite.md): nodes owned by the site layer, never rebuilt by the permission projection.
    Page, List, ListItem,
}

public enum PrincipalKind { User, Group, OrgUnit, OrgUnitTree, SpaceGroup, Everyone, Guest, Link, Role }

public enum SpaceGroupKind { Owners, Members, Contributors, Approvers, Visitors, Custom }

public enum AclSource { Direct, SpaceDefault, Link, Inherited, Emergency }

public enum AccessRequestStatus { Pending, Approved, Rejected, Expired }

/// <summary>Who a sharing link works for (spec 5.3): people who already have access, anyone signed in, listed people, anyone.</summary>
public enum ShareLinkScope { Existing, Organization, Specific, Anyone, Invited }

/// <summary>How far sharing may go outside the organization (spec 5.4), from strictest to widest; the strictest tier wins.</summary>
public enum ExternalSharing { Off, ExistingGuests, NewAndExistingGuests, Anyone }

/// <summary>Who decides access requests in a Space: whoever manages the item's permissions, or only the Space's owners.</summary>
public enum AccessRequestDeciders { ItemManagers, SpaceOwners }

public enum OwnershipTransferStatus { Pending, Accepted, Declined, Cancelled }

/// <summary>Spec 1.4: only major versions (1, 2, 3…) or major and minor (1.0, 1.1, 1.2 → "Xuất bản" 2.0).</summary>
public enum VersioningMode { Major, MajorMinor }

/// <summary>SharePoint "Draft item security": who sees drafts (minor versions) and files waiting for approval, besides their author.</summary>
public enum DraftVisibility { Editors, Readers, Approvers }

/// <summary>Spec 1.4: types of a library's metadata columns.</summary>
public enum ColumnType
{
    Text, MultilineText, Number, DateTime, Choice, MultiChoice, Boolean, Person, Catalog, Link, Tags,
    // BlueSite shared column engine (Z2): lists and libraries.
    Currency, Image, Lookup, Calculated, Term, Rating,
    // SP-202: a place — an address, or "lat, lon" — shown with a link to the map.
    Location,
}

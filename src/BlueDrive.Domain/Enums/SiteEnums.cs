namespace BlueDrive.Domain.Enums;

// BlueSite (PROMPT_BlueSite_ClaudeCode.md). Stored as snake_case strings like the other enums of this namespace.

/// <summary>Team site (people working together) or communication site (few authors, many readers).</summary>
public enum SiteType { Team, Communication }

/// <summary>Team sites: anyone in the organisation may see it (public) or only its members (private).</summary>
public enum SitePrivacy { Public, Private }

/// <summary>Administrator lock (spec 6.1.6): read only for everyone, or nobody may open the site.</summary>
public enum SiteLockState { None, ReadOnly, NoAccess }

/// <summary>
/// What a browser or app on a device that is not the organisation's may do (OD-086, SP-296), from the least to the most strict: everything;
/// the web without downloading, printing or copying, and no apps; nothing.
/// </summary>
public enum UnmanagedDeviceAccess { Full, WebOnly, Blocked }

public enum SiteRequestStatus { Pending, Approved, Rejected, Cancelled }

/// <summary>Site access review (spec 7.5): sent to the owners, confirmed by one of them, or expired at its due date.</summary>
public enum AccessReviewStatus { Pending, Confirmed, Expired }

/// <summary>Third-party web part package (Phase 10): submitted, then approved (offered in the toolbox) or rejected; an approved one can be disabled.</summary>
public enum CustomWebPartStatus { Pending, Approved, Rejected, Disabled }

/// <summary>Kind of list change sent to webhooks (no item data: the receiver reads the item with its own rights, as SharePoint does).</summary>
public enum ListChangeKind { Added, Updated, Deleted, Restored }

/// <summary>Organisation asset library (spec 7.3): approved images, document templates, fonts.</summary>
public enum OrgAssetKind { Images, Templates, Fonts }

/// <summary>Where a navigation node is shown.</summary>
public enum NavigationArea { Site, Footer, Hub, Global }

/// <summary>What a navigation node points at (a URL, or an object kept up to date when it moves or is renamed).</summary>
public enum NavigationTargetKind { Url, Site, Page, List, Library, Label }

public enum FollowTargetKind { Site, Page, News }

public enum TemplateApplicationStatus { Running, Succeeded, Failed }

public enum PageLayout { Article, Home, Blank, App }

/// <summary>Draft (never published, or unpublished), published, waiting for its time, waiting for approval.</summary>
public enum PageStatus { Draft, Published, Scheduled, PendingApproval }

public enum NewsKind { Page, Link }

public enum TranslationStatus { NotStarted, InProgress, Done, NeedsUpdate }

public enum PageApprovalStatus { Pending, Approved, Rejected, Cancelled }

public enum ViewDevice { Desktop, Mobile }

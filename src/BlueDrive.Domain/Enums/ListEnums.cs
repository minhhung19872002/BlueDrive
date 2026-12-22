namespace BlueDrive.Domain.Enums;

// BlueSite lists (PROMPT_BlueSite_ClaudeCode.md 6.4). Stored as snake_case strings like the other enums of this namespace.

/// <summary>Built-in list templates (BlueSite's own designs) or a custom list.</summary>
public enum ListTemplate { Custom, Events, Issues, Assets, Onboarding, Requests, WorkProgress, ContentScheduler, EventItinerary, Recruitment, TravelRequests }

/// <summary>Content approval of a list item (spec 6.4.6).</summary>
public enum ItemApprovalStatus { Approved, Pending, Rejected, Draft }

public enum ListRuleTrigger { ItemCreated, ColumnChanged, ItemDeleted, DateReached }

public enum ListRuleAction { Notify, SetValue }

/// <summary>Who owns the column set: a document library, a list, or (Phase 6) a content type.</summary>
public enum ColumnOwnerKind { Library, List, ContentType }

/// <summary>How a view shows items (spec 6.4.3).</summary>
public enum ViewKind { List, Compact, Gallery, Board, Calendar }

/// <summary>Deleting an item another list looks up: refused, or the looking-up items deleted too.</summary>
public enum LookupDeleteBehavior { Restrict, Cascade }

public enum ContentTypeScope { Tenant, Hub, Site }

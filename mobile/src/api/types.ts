// DTOs mirroring the BlueDrive ASP.NET Core API (JSON camelCase, enums snake_case).

export type MediaType =
  | 'image' | 'video' | 'audio' | 'document' | 'spreadsheet' | 'presentation'
  | 'pdf' | 'infographic' | 'epub' | 'archive' | 'design' | 'other';
export type ApprovalStatus = 'draft' | 'pending' | 'approved' | 'rejected';
export type ScanStatus = 'pending' | 'scanning' | 'clean' | 'infected' | 'skipped' | 'too_large' | 'failed';
export type WorkspaceType = 'personal' | 'group' | 'organization' | 'vault';
export type WorkspaceMemberRole = 'owner' | 'manager' | 'editor' | 'uploader' | 'approver' | 'viewer';
export type ItemType = 'file' | 'folder';
export type AccessLevel = 'none' | 'view' | 'download' | 'edit' | 'manage';

export interface Paged<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

/** A row of the bell: title and body come in the language of the app. */
export interface AppNotification {
  id: string;
  type: string;
  title: string;
  body: string | null;
  link: string | null;
  isRead: boolean;
  createdAt: string;
}

export interface UserProfile {
  id: string;
  username: string;
  fullName: string;
  email?: string | null;
  phone?: string | null;
  organizationId?: string | null;
  organizationName?: string | null;
  position?: string | null;
  avatarFileId?: string | null;
  roles: string[];
  permissions: string[];
  quotaBytes: number;
  usedBytes: number;
  lastLoginAt?: string | null;
  personalWorkspaceId?: string | null;
}

export interface DriveItem {
  id: string;
  type: ItemType;
  name: string;
  workspaceId: string;
  parentId?: string | null;
  sizeBytes: number;
  mediaType?: MediaType | null;
  extension?: string | null;
  mimeType?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  createdBy?: string | null;
  createdByName?: string | null;
  isStarred: boolean;
  hasThumbnail: boolean;
  approvalStatus?: ApprovalStatus | null;
  versionNo?: number | null;
  title?: string | null;
  tags?: string[] | null;
  workspaceName?: string | null;
  thumbnailUrl?: string | null;
}

export interface Breadcrumb {
  id: string | null;
  name: string;
}

export interface AccessFlags {
  canView: boolean;
  canDownload: boolean;
  canEdit: boolean;
  canUpload: boolean;
  canManage: boolean;
  canApprove: boolean;
  workspaceLocked: boolean;
}

export interface FolderInfo {
  id: string | null;
  name: string;
  workspaceId: string;
  workspaceName: string;
  workspaceType: WorkspaceType;
  parentId?: string | null;
  requiresApproval: boolean;
  breakInheritance: boolean;
  breadcrumb: Breadcrumb[];
  access: AccessFlags;
}

export interface FolderTreeNode {
  id: string;
  parentId?: string | null;
  name: string;
  children: FolderTreeNode[];
}

export interface FileVersion {
  id: string;
  versionNo: number;
  sizeBytes: number;
  changeNote?: string | null;
  createdBy?: string | null;
  createdByName?: string | null;
  createdAt: string;
  isCurrent: boolean;
}

export interface CatalogTag {
  id: string;
  catalogId: string;
  catalogName: string;
  name: string;
}

export interface FileDetail {
  id: string;
  name: string;
  title?: string | null;
  description?: string | null;
  tags: string[];
  extension: string;
  mimeType: string;
  mediaType: MediaType;
  mediaTypeName: string;
  sizeBytes: number;
  workspaceId: string;
  workspaceName: string;
  workspaceType: WorkspaceType;
  folderId?: string | null;
  location: Breadcrumb[];
  createdBy?: string | null;
  createdByName?: string | null;
  createdAt: string;
  updatedBy?: string | null;
  updatedByName?: string | null;
  updatedAt?: string | null;
  approvalStatus: ApprovalStatus;
  rejectionReason?: string | null;
  scanStatus: ScanStatus;
  width?: number | null;
  height?: number | null;
  durationSeconds?: number | null;
  hasThumbnail: boolean;
  hasPreview: boolean;
  checksumSha256?: string | null;
  catalogs: CatalogTag[];
  versions: FileVersion[];
  isStarred: boolean;
  access: AccessFlags;
  isDeleted: boolean;
  /** Content may not be opened by this user: malware found, or still being scanned and not the uploader. */
  contentBlocked: boolean;
  /** Spec 7.1 / 11.9: the effective sensitivity label and whether the viewer sees a watermark ("Chỉ xem" or the label asks for one). */
  labelName?: string | null;
  labelColor?: string | null;
  watermark?: boolean;
  thumbnailUrl?: string | null;
  previewUrl?: string | null;
}

export interface DownloadUrl {
  url: string;
  expiresAt: string;
  fileName: string;
  mimeType: string;
  sizeBytes: number;
}

/** Personal Vault (OD-013). */
export interface Vault {
  /** Null until the person sets it up. */
  workspaceId: string | null;
  open: boolean;
  /** When it closes by itself, while open in this session. */
  expiresAt: string | null;
}

export interface Workspace {
  id: string;
  name: string;
  description?: string | null;
  type: WorkspaceType;
  organizationId?: string | null;
  organizationName?: string | null;
  ownerId: string;
  ownerName: string;
  quotaBytes: number;
  usedBytes: number;
  isLocked: boolean;
  myRole?: WorkspaceMemberRole | null;
  memberCount: number;
  createdAt: string;
}

export interface SharedItem {
  item: DriveItem;
  shareId: string;
  sharedBy: string;
  sharedByName: string;
  accessLevel: AccessLevel;
  message?: string | null;
  sharedAt: string;
}

export interface SearchHit {
  item: DriveItem;
  location: string;
  highlightedName?: string | null;
  highlightedTitle?: string | null;
  snippet?: string | null;
  rank: number;
  uploaderOrganization?: string | null;
}

export interface SearchResult extends Paged<SearchHit> {
  terms: string[];
  elapsedMs: number;
  /** True when the server stopped counting: there are more than `total` matches. */
  totalCapped?: boolean;
}

export interface ShareLink {
  id: string;
  token: string;
  url: string;
  allowDownload: boolean;
  expiresAt?: string | null;
  status: string;
}

/** OD-199: someone found by name or email to share with. */
export interface UserLookup {
  id: string;
  username: string;
  fullName: string;
  organizationName: string | null;
}

/** A directory group to share with. */
export interface UserGroup {
  id: string;
  name: string;
}

/** Whom a grant goes to. */
export interface ShareTarget {
  kind: 'user' | 'group';
  id: string;
}

/** A permission level offered when sharing (Viewer, Editor…). */
export interface PermissionLevel {
  id: string;
  code: string;
  name: string;
  sortOrder: number;
}

/** One row of "who has access" of a file or folder. */
export interface ItemPermission {
  id: string;
  principalKind: string;
  principalId: string;
  principalName: string;
  detail: string | null;
  levelId: string;
  levelName: string;
  expiresAt: string | null;
  origin: 'direct' | 'inherited' | 'space';
  originLabel: string;
  editable: boolean;
}

export interface ItemPermissions {
  itemId: string;
  canShare: boolean;
  canManage: boolean;
  ownerName: string | null;
  entries: ItemPermission[];
}

export interface OfficeConfig {
  provider: string;
  apiScriptUrl: string;
  config: Record<string, unknown>;
  mode: string;
}

export interface TypeSlice {
  mediaType: MediaType;
  name: string;
  bytes: number;
  files: number;
}

export interface PersonalDashboard {
  workspaceId: string;
  usedBytes: number;
  quotaBytes: number;
  percent: number;
  myFiles: number;
  sharedWithMe: number;
  starred: number;
  inTrash: number;
  byType: TypeSlice[];
}

export interface UploadResult {
  fileId: string;
  versionId: string;
  versionNo: number;
  name: string;
  approvalStatus: ApprovalStatus;
}

export interface ItemRef {
  type: ItemType;
  id: string;
}

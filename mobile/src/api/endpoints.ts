import { t } from '@/i18n';
import type { OrgMessage } from '@/utils/orgMessagePlan';
import { absoluteUrl, api, ApiError, parseError, USER_AGENT } from './client';
import type {
  AppNotification, DownloadUrl, DriveItem, FileDetail, FolderInfo, FolderTreeNode, ItemPermissions, ItemRef, OfficeConfig, Paged,
  PermissionLevel, PersonalDashboard, SearchResult, SharedItem, ShareLink, ShareTarget, UserGroup, UserLookup, UserProfile, Vault, Workspace, WorkspaceType,
} from './types';

export const PAGE_SIZE = 30;

// ---------- Auth ----------
export const authApi = {
  me: () => api<UserProfile>('/auth/me'),
  branding: () => api<Record<string, string>>('/auth/branding', { auth: false, timeoutMs: 10_000 }),
};

// ---------- Feedback (BlueAdmin contract 11.1) ----------
export type FeedbackKind = 'praise' | 'problem' | 'suggestion';
export const FEEDBACK_AREAS = ['files', 'sharing', 'office', 'sync', 'sites', 'search', 'mobile', 'admin', 'other'] as const;
export type FeedbackArea = (typeof FEEDBACK_AREAS)[number];
export const feedbackApi = {
  /** The server keeps the sender only with contactAllowed. */
  send: (body: { kind: FeedbackKind; rating: number | null; text: string; area: FeedbackArea; platform: 'android' | 'ios'; appVersion: string; contactAllowed: boolean }) =>
    api<void>('/feedback', { method: 'POST', body, responseType: 'none' }),
};

// ---------- Notifications ----------
export const notificationApi = {
  list: (page: number) => api<Paged<AppNotification>>('/notifications', { query: { page, pageSize: PAGE_SIZE } }),
  unreadCount: () => api<{ count: number }>('/notifications/unread-count'),
  /** No ids: all of them. */
  markRead: (ids: string[]) => api<{ updated: number }>('/notifications/mark-read', { method: 'POST', body: ids }),
};

// ---------- Messages of the organization (P-DRIVE-16) ----------
export const orgMessageApi = {
  list: async () => (await api<{ items: OrgMessage[] }>('/launcher/messages')).items,
  /** BlueAdmin only counts people; a report that fails is dropped. */
  report: (id: string, event: 'SHOWN' | 'CLICKED' | 'DISMISSED') =>
    void api<void>(`/launcher/messages/${encodeURIComponent(id)}/events`, { method: 'POST', body: { event }, responseType: 'none' }).catch(() => undefined),
};

// ---------- Push notifications (OD-172) ----------
export const pushApi = {
  /** Whether this server can send to phones. */
  available: () => api<{ android: boolean; ios: boolean }>('/push-devices/available'),
  register: (body: { platform: 'android' | 'ios'; token: string; language: 'en' | 'vi'; sandbox: boolean }) =>
    api<void>('/push-devices', { method: 'PUT', body, responseType: 'none' }),
  /** This sign-in on this phone. */
  remove: () => api<void>('/push-devices', { method: 'DELETE', responseType: 'none', timeoutMs: 5_000 }),
};

// ---------- Personal Vault (OD-013) ----------
export const vaultApi = {
  get: () => api<Vault>('/vault'),
  open: () => api<Vault>('/vault/open', { method: 'POST' }),
  extend: () => api<Vault>('/vault/extend', { method: 'POST' }),
  /** `here`: in this session only; otherwise in every session of the person. */
  lock: (here: boolean) => api<Vault>('/vault/lock', { method: 'POST', query: { here } }),
};

// ---------- Drive ----------
export const driveApi = {
  items: (workspaceId: string, folderId: string | null | undefined, page: number, sort?: string) =>
    api<Paged<DriveItem>>(`/workspaces/${workspaceId}/items`, { query: { folderId, page, pageSize: PAGE_SIZE, sort } }),
  folderInfo: (workspaceId: string, folderId?: string | null) =>
    api<FolderInfo>(`/workspaces/${workspaceId}/folder-info`, { query: { folderId } }),
  folderTree: (workspaceId: string) => api<FolderTreeNode[]>(`/workspaces/${workspaceId}/folder-tree`),
  workspaces: (type?: WorkspaceType) => api<Workspace[]>('/workspaces', { query: { type } }),
  workspace: (id: string) => api<Workspace>(`/workspaces/${id}`),
  file: (id: string, recordView = false) => api<FileDetail>(`/files/${id}`, { query: { recordView } }),
  renameFile: (id: string, name: string) => api<void>(`/files/${id}/name`, { method: 'PUT', body: { name }, responseType: 'none' }),
  renameFolder: (id: string, name: string) => api<void>(`/folders/${id}`, { method: 'PUT', body: { name }, responseType: 'none' }),
  createFolder: (workspaceId: string, parentId: string | null | undefined, name: string) =>
    api<DriveItem>('/folders', { method: 'POST', body: { workspaceId, parentId: parentId ?? null, name } }),
  setStar: (itemType: 'file' | 'folder', itemId: string, starred: boolean) =>
    api<void>('/favorites', { method: 'PUT', body: { itemType, itemId, starred }, responseType: 'none' }),
  favorites: () => api<DriveItem[]>('/favorites'),
  copy: (items: ItemRef[], targetWorkspaceId: string, targetFolderId: string | null) =>
    api<{ copied: number }>('/items/copy', { method: 'POST', body: { items, targetWorkspaceId, targetFolderId }, timeoutMs: 120_000 }),
  move: (items: ItemRef[], targetWorkspaceId: string, targetFolderId: string | null) =>
    api<{ moved: number }>('/items/move', { method: 'POST', body: { items, targetWorkspaceId, targetFolderId }, timeoutMs: 120_000 }),
  remove: (items: ItemRef[]) => api<{ deleted: number }>('/items/delete', { method: 'POST', body: { items } }),
  /** A special folder of the caller's own Drive, made when missing. */
  specialFolder: (kind: 'camera-roll') => api<{ id: string; name: string; workspaceId: string }>(`/me/special-folders/${kind}`, { method: 'POST' }),
  recent: (take = 50) => api<DriveItem[]>('/recent', { query: { take } }),
  downloadUrl: (id: string, inline: boolean) => api<DownloadUrl>(`/files/${id}/download-url`, { query: { inline } }),
  sharedWithMe: (page: number) => api<Paged<SharedItem>>('/shares/with-me', { query: { page, pageSize: PAGE_SIZE } }),
  createShareLink: (resourceType: 'file' | 'folder', resourceId: string, allowDownload: boolean, expiresAt?: string | null) =>
    api<ShareLink>('/share-links', {
      method: 'POST',
      body: { resourceType, resourceId, allowDownload, expiresAt: expiresAt ?? null, maxAccessCount: null, requireLogin: false },
    }),
  // OD-199: invite people, change or remove their access (the same API as the web share dialog).
  lookupUsers: (q: string, signal?: AbortSignal) => api<UserLookup[]>('/users/lookup', { query: { q, take: 20 }, signal }),
  lookupGroups: (q: string, signal?: AbortSignal) => api<Paged<UserGroup>>('/user-groups', { query: { q, page: 1, pageSize: 20 }, signal }),
  permissionLevels: () => api<PermissionLevel[]>('/permission-levels'),
  itemPermissions: (itemId: string) => api<ItemPermissions>(`/items/${itemId}/permissions`),
  grant: (itemId: string, targets: ShareTarget[], emails: string[], levelId: string, notify: boolean, message: string | null) =>
    api<{ granted: number }>(`/items/${itemId}/permissions`, {
      method: 'POST',
      body: { targets, emails, levelId, expiresAt: null, notify, message },
    }),
  changeLevel: (itemId: string, entryId: string, levelId: string) =>
    api<void>(`/items/${itemId}/permissions/${entryId}`, { method: 'PATCH', body: { levelId }, responseType: 'none' }),
  revoke: (itemId: string, entryId: string) =>
    api<void>(`/items/${itemId}/permissions/${entryId}`, { method: 'DELETE', responseType: 'none' }),
  officeConfig: (fileId: string) => api<OfficeConfig>(`/office/config/${fileId}`, { query: { view: true, mobile: true } }),
  dashboard: () => api<PersonalDashboard>('/dashboards/personal'),
  search: (q: string, page: number, workspaceId?: string) =>
    api<SearchResult>('/search', { query: { q, page, pageSize: PAGE_SIZE, workspaceId } }),
};

/** Fetch a signed content URL (no auth header needed) as text, limited to maxBytes via Range. */
export async function fetchSignedText(relativeUrl: string, maxBytes = 1024 * 1024): Promise<{ text: string; truncated: boolean }> {
  const url = absoluteUrl(relativeUrl)!;
  let res: Response;
  try {
    res = await fetch(url, { headers: { Range: `bytes=0-${maxBytes - 1}`, 'User-Agent': USER_AGENT } });
  } catch {
    throw new ApiError(t('common.networkError'), 0);
  }
  if (!res.ok) throw await parseError(res);
  const text = await res.text();
  const range = res.headers.get('content-range');
  const total = range ? Number(range.split('/')[1]) : NaN;
  return { text, truncated: res.status === 206 && Number.isFinite(total) && total > maxBytes };
}

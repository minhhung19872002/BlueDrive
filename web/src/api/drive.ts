import { api } from './client'
import { cleanParams } from './http'
import type {
  DownloadUrl,
  DriveItem,
  FileDetail,
  FolderInfo,
  FolderTreeNode,
  ItemRef,
  ListItemsParams,
  TrashItem,
  UpdateMetadataRequest,
  UploadMetadata,
  UploadResult,
} from '@/types/drive'
import type { Paged, PageParams } from '@/types/common'

// ---------- Listing ----------
export async function listItems(workspaceId: string, params: ListItemsParams): Promise<Paged<DriveItem>> {
  const { data } = await api.get<Paged<DriveItem>>(`/workspaces/${workspaceId}/items`, { params: cleanParams(params) })
  return data
}

/** A file of the target folder that already has the name of a file about to be uploaded (OD-038). */
export interface UploadConflict {
  name: string
  fileId: string
  /** The person may add a version to it: "Replace" uploads a new version. */
  canReplace: boolean
}

export async function getUploadConflicts(workspaceId: string, folderId: string | null, names: string[]): Promise<UploadConflict[]> {
  const { data } = await api.post<UploadConflict[]>(`/workspaces/${workspaceId}/upload-conflicts`, { folderId, names })
  return data
}

export async function getFolderInfo(workspaceId: string, folderId: string | null): Promise<FolderInfo> {
  const { data } = await api.get<FolderInfo>(`/workspaces/${workspaceId}/folder-info`, {
    params: cleanParams({ folderId }),
  })
  return data
}

export async function getFolderTree(workspaceId: string): Promise<FolderTreeNode[]> {
  const { data } = await api.get<FolderTreeNode[]>(`/workspaces/${workspaceId}/folder-tree`)
  return data
}

/** OD-009: a photo or video of "My files". */
export interface Photo {
  item: DriveItem
  /** The camera's clock without a zone; null: unknown (the upload date counts). */
  takenAt: string | null
  durationSeconds: number | null
}

export interface PhotoPage {
  items: Photo[]
  nextCursor: string | null
}

export interface PhotoMonth {
  year: number
  month: number
  count: number
}

export async function listPhotos(month: string | null, cursor: string | null): Promise<PhotoPage> {
  const { data } = await api.get<PhotoPage>('/photos', { params: cleanParams({ month, cursor }) })
  return data
}

export async function listPhotoMonths(): Promise<PhotoMonth[]> {
  const { data } = await api.get<PhotoMonth[]>('/photos/months')
  return data
}

/** Photos taken on this day (yyyy-MM-dd, the viewer's own) of earlier years. */
export async function photosOnThisDay(date: string): Promise<Photo[]> {
  const { data } = await api.get<Photo[]>('/photos/on-this-day', { params: { date } })
  return data
}

export async function listRecent(take = 50): Promise<DriveItem[]> {
  const { data } = await api.get<DriveItem[]>('/recent', { params: { take } })
  return data
}

export async function listFavorites(): Promise<DriveItem[]> {
  const { data } = await api.get<DriveItem[]>('/favorites')
  return data
}

export async function setFavorite(item: ItemRef, starred: boolean): Promise<void> {
  await api.put('/favorites', { itemType: item.type, itemId: item.id, starred })
}

export type FolderAlertFrequency = 'immediate' | 'daily'

export interface FolderAlert {
  on: boolean
  frequency: FolderAlertFrequency
}

/** A group or library pinned to "Quick access" in the side menu (OD-167). */
export interface QuickAccessPlace {
  workspaceId: string
  name: string
  type: 'personal' | 'group' | 'organization'
  status: 'active' | 'archived' | 'deleted'
  pinnedAt: string
}

export const QUICK_ACCESS_KEY = ['workspaces', 'quick-access']

export async function listQuickAccess(): Promise<QuickAccessPlace[]> {
  const { data } = await api.get<QuickAccessPlace[]>('/workspaces/quick-access')
  return data
}

export async function setQuickAccess(workspaceId: string, pinned: boolean) {
  await api.put(`/workspaces/${workspaceId}/quick-access`, { pinned })
}

/** "Notify me" of a folder or library (SP-182) for the signed-in person. */
export async function getFolderAlert(workspaceId: string, folderId: string | null): Promise<FolderAlert> {
  const { data } = await api.get<FolderAlert>(`/workspaces/${workspaceId}/alert`, { params: cleanParams({ folderId }) })
  return data
}

/** null turns it off. */
export async function setFolderAlert(workspaceId: string, folderId: string | null, frequency: FolderAlertFrequency | null): Promise<FolderAlert> {
  const { data } = await api.put<FolderAlert>(`/workspaces/${workspaceId}/alert`, { folderId, on: frequency !== null, frequency: frequency ?? 'immediate' })
  return data
}

/** Items pinned to the top of a folder (SP-177, at most three). */
export async function listPinned(workspaceId: string, folderId: string | null): Promise<DriveItem[]> {
  const { data } = await api.get<DriveItem[]>(`/workspaces/${workspaceId}/pinned`, { params: cleanParams({ folderId }) })
  return data
}

export async function setPinned(item: ItemRef, pinned: boolean): Promise<void> {
  await api.put('/pinned', { resourceType: item.type, id: item.id, pinned })
}

// ---------- Folders & files ----------
export async function createFolder(workspaceId: string, parentId: string | null, name: string): Promise<DriveItem> {
  const { data } = await api.post<DriveItem>('/folders', { workspaceId, parentId, name })
  return data
}

export async function updateFolder(id: string, body: { name?: string | null }): Promise<void> {
  await api.put(`/folders/${id}`, { name: body.name ?? null })
}

/** `recordView` = the user actually opened the file (adds it to "Gần đây"); false for info panels. */
export interface FileViewer {
  userId: string
  name: string
  lastOpenedAt: string
}

/** OneDrive's "file viewers" (editors only); shown=false when the organisation hides names. */
export interface FileViewers {
  shown: boolean
  total: number
  viewers: FileViewer[]
}

export const getFileViewers = (id: string) => api.get<FileViewers>(`/files/${id}/viewers`).then((r) => r.data)

export async function getFile(id: string, recordView = false): Promise<FileDetail> {
  const { data } = await api.get<FileDetail>(`/files/${id}`, { params: recordView ? { recordView: true } : undefined })
  return data
}

export async function renameFile(id: string, name: string): Promise<void> {
  await api.put(`/files/${id}/name`, { name })
}

export async function updateFileMetadata(body: UpdateMetadataRequest): Promise<{ updated: number }> {
  const { data } = await api.put<{ updated: number }>('/files/metadata', body)
  return data
}

export async function moveItems(items: ItemRef[], targetWorkspaceId: string, targetFolderId: string | null): Promise<{ moved: number }> {
  const { data } = await api.post<{ moved: number }>('/items/move', { items, targetWorkspaceId, targetFolderId })
  return data
}

export async function copyItems(items: ItemRef[], targetWorkspaceId: string, targetFolderId: string | null): Promise<{ copied: number }> {
  const { data } = await api.post<{ copied: number }>('/items/copy', { items, targetWorkspaceId, targetFolderId })
  return data
}

/** Move to trash. */
export async function deleteItems(items: ItemRef[]): Promise<{ deleted: number }> {
  const { data } = await api.post<{ deleted: number }>('/items/delete', { items })
  return data
}

// ---------- Trash ----------
export async function listTrash(workspaceId: string, params: PageParams, stage: 1 | 2 = 1): Promise<Paged<TrashItem>> {
  const { data } = await api.get<Paged<TrashItem>>(`/workspaces/${workspaceId}/trash`, { params: cleanParams({ ...params, stage }) })
  return data
}

/** "Thùng rác của tôi": what is mine and was deleted, everywhere (my drive; elsewhere what I made or deleted). */
export async function listMyTrash(params: PageParams): Promise<Paged<TrashItem>> {
  const { data } = await api.get<Paged<TrashItem>>('/trash/mine', { params: cleanParams(params) })
  return data
}

export async function restoreItems(items: ItemRef[]): Promise<{ restored: number }> {
  const { data } = await api.post<{ restored: number }>('/trash/restore', { items })
  return data
}

/** OD-098, SP-271: a drive or a Space's library as it was at an earlier moment. */
export interface RestoreDay {
  /** yyyy-MM-dd, the viewer's own day. */
  day: string
  changes: number
}

export interface RestoreChange {
  seq: number
  op: 'create' | 'update_content' | 'rename' | 'move' | 'delete' | 'restore'
  itemType: 'file' | 'folder'
  name: string | null
  previousName: string | null
  by: string | null
  occurredAt: string
}

export interface RestoreChanges {
  items: RestoreChange[]
  nextBefore: number | null
}

export interface RestorePreview {
  toTrash: number
  fromTrash: number
  moved: number
  renamed: number
  content: number
  unavailable: number
}

export interface RestoreRun {
  done: number
  /** Call again with the same moment for the rest. */
  more: boolean
  failed: number
  failedNames: string[]
}

export async function restoreDays(workspaceId: string): Promise<RestoreDay[]> {
  const { data } = await api.get<RestoreDay[]>(`/workspaces/${workspaceId}/point-restore/days`, { params: { offsetMinutes: -new Date().getTimezoneOffset() } })
  return data
}

export async function restoreChanges(workspaceId: string, before: number | null): Promise<RestoreChanges> {
  const { data } = await api.get<RestoreChanges>(`/workspaces/${workspaceId}/point-restore/changes`, { params: cleanParams({ before }) })
  return data
}

export async function restorePreview(workspaceId: string, at: string): Promise<RestorePreview> {
  const { data } = await api.get<RestorePreview>(`/workspaces/${workspaceId}/point-restore/preview`, { params: { at } })
  return data
}

export async function restoreToPoint(workspaceId: string, at: string): Promise<RestoreRun> {
  const { data } = await api.post<RestoreRun>(`/workspaces/${workspaceId}/point-restore`, { at })
  return data
}

export async function purgeItems(items: ItemRef[]): Promise<{ purged: number }> {
  const { data } = await api.post<{ purged: number }>('/trash/purge', items)
  return data
}

export async function emptyTrash(workspaceId: string, stage: 1 | 2 = 1): Promise<{ purged: number }> {
  // The server deletes for a few seconds per call and says how many items are left (review D3).
  let purged = 0
  for (let round = 0; round < 100; round++) {
    const { data } = await api.post<{ purged: number; remaining?: number }>(`/workspaces/${workspaceId}/trash/empty`, null, { params: { stage } })
    purged += data.purged
    if (!data.remaining || data.purged === 0) break
  }
  return { purged }
}

// ---------- Content ----------
/** Short-lived signed URL (`/api/v1/content/{token}`) usable directly in img/video/iframe or for navigation. */
export async function getDownloadUrl(fileId: string, inline: boolean, versionId?: string): Promise<DownloadUrl> {
  const { data } = await api.get<DownloadUrl>(`/files/${fileId}/download-url`, {
    params: cleanParams({ inline, versionId }),
  })
  return data
}

export interface ArchiveEntry {
  path: string
  isFolder: boolean
  sizeBytes: number
  compressedBytes: number
  modifiedAt: string | null
}

export interface ArchiveListing {
  entries: ArchiveEntry[]
  total: number
  truncated: boolean
}

/** What a .zip holds (OD-126): read on the server from the archive's directory, needs view access. */
export async function getArchiveEntries(fileId: string): Promise<ArchiveListing> {
  const { data } = await api.get<ArchiveListing>(`/files/${fileId}/archive`)
  return data
}

export async function getZipUrl(items: ItemRef[]): Promise<DownloadUrl> {
  const { data } = await api.post<DownloadUrl>('/downloads/zip', { items })
  return data
}

/** Start a browser download from a signed URL (attachment disposition: the page does not navigate). */
export function startDownload(url: string): void {
  const a = document.createElement('a')
  a.href = url
  a.rel = 'noopener'
  document.body.appendChild(a)
  a.click()
  a.remove()
}

// ---------- Upload ----------
export async function completeUpload(tusId: string, meta: UploadMetadata): Promise<UploadResult> {
  const { data } = await api.post<UploadResult>(`/uploads/${encodeURIComponent(tusId)}/complete`, meta)
  return data
}

/** Spec 1.2: a shortcut to a file or folder (in Drive của tôi unless a place is given). */
export async function createShortcut(targetId: string, workspaceId?: string, folderId?: string | null): Promise<{ id: string }> {
  const { data } = await api.post<{ id: string }>('/shortcuts', { targetId, workspaceId, folderId })
  return data
}

export async function deleteShortcut(id: string): Promise<void> {
  await api.delete(`/shortcuts/${id}`)
}

export interface MovePreview {
  lose: string[]
  gain: string[]
  ownershipToSpace: boolean
  blocked: boolean
  blockedReason: string | null
}

/** Spec 1.1: before moving, who will lose / get access from the place. */
export async function previewMove(items: ItemRef[], targetWorkspaceId: string, targetFolderId: string | null): Promise<MovePreview> {
  const { data } = await api.post<MovePreview>('/items/move-preview', { items, targetWorkspaceId, targetFolderId })
  return data
}

export interface OwnershipTransfer {
  id: string
  itemId: string
  itemType: 'file' | 'folder'
  itemName: string
  fromUserId: string
  fromName: string
  toUserId: string
  toName: string
  status: 'pending' | 'accepted' | 'declined' | 'cancelled'
  createdAt: string
  decidedAt: string | null
}

/** Spec 1.1: offer an item of my drive to someone (they accept or decline). */
export async function offerOwnership(itemId: string, toUserId: string): Promise<void> {
  await api.post('/ownership-transfers', { itemId, toUserId })
}

export async function listOwnershipTransfers(incoming: boolean): Promise<OwnershipTransfer[]> {
  const { data } = await api.get<OwnershipTransfer[]>('/ownership-transfers', { params: { incoming } })
  return data
}

export async function getOwnershipTransfer(id: string): Promise<OwnershipTransfer> {
  const { data } = await api.get<OwnershipTransfer>(`/ownership-transfers/${id}`)
  return data
}

export async function decideOwnership(id: string, action: 'accept' | 'decline' | 'cancel'): Promise<void> {
  await api.post(`/ownership-transfers/${id}/${action}`)
}

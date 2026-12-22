import { api } from './client'
import type { DriveItem } from '@/types/drive'
import type { ColumnValue, LibraryColumn } from './libraries'

/** SP-172: a folder handled as one piece of work — shared column values, versions of the whole set. */
export interface DocumentSetVersion {
  id: string
  number: number
  comment: string | null
  createdAt: string
  createdByName: string | null
  fileCount: number
}

export interface DocumentSet {
  id: string
  name: string
  description: string | null
  canEdit: boolean
  columns: { column: LibraryColumn; shared: boolean; value: ColumnValue }[]
  versions: DocumentSetVersion[]
}

export interface DocumentSetFile {
  fileId: string
  name: string
  path: string
  state: 'same' | 'changed' | 'gone'
}

export async function getDocumentSet(folderId: string): Promise<DocumentSet> {
  const { data } = await api.get<DocumentSet>(`/folders/${folderId}/document-set`)
  return data
}

export async function createDocumentSet(workspaceId: string, parentId: string | null, name: string, description: string | null): Promise<DriveItem> {
  const { data } = await api.post<DriveItem>(`/workspaces/${workspaceId}/document-sets`, { parentId, name, description })
  return data
}

export async function saveDocumentSet(folderId: string, description: string | null, shared: Record<string, ColumnValue>): Promise<void> {
  await api.put(`/folders/${folderId}/document-set`, { description, shared })
}

export async function removeDocumentSet(folderId: string): Promise<void> {
  await api.delete(`/folders/${folderId}/document-set`)
}

export async function captureDocumentSet(folderId: string, comment: string | null): Promise<{ number: number }> {
  const { data } = await api.post<{ number: number }>(`/folders/${folderId}/document-set/versions`, { comment })
  return data
}

export async function getDocumentSetVersion(folderId: string, versionId: string): Promise<DocumentSetFile[]> {
  const { data } = await api.get<DocumentSetFile[]>(`/folders/${folderId}/document-set/versions/${versionId}`)
  return data
}

export async function restoreDocumentSet(folderId: string, versionId: string): Promise<{ restored: number; skipped: string[] }> {
  const { data } = await api.post<{ restored: number; skipped: string[] }>(`/folders/${folderId}/document-set/versions/${versionId}/restore`)
  return data
}

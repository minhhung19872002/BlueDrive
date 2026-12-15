import { api } from './client'
import type { FileVersion } from '@/types/drive'

export async function listVersions(fileId: string): Promise<FileVersion[]> {
  const { data } = await api.get<FileVersion[]>(`/files/${fileId}/versions`)
  return data
}

/** OneDrive's "Delete" of one old version (OD-094); the current and the published version stay. */
export async function deleteVersion(fileId: string, versionId: string): Promise<{ deleted: number; freedBytes: number }> {
  const { data } = await api.delete<{ deleted: number; freedBytes: number }>(`/files/${fileId}/versions/${versionId}`)
  return data
}

/** Restore an old version: the server creates a new current version with the same content. */
export async function restoreVersion(fileId: string, versionId: string): Promise<FileVersion> {
  const { data } = await api.post<FileVersion>(`/files/${fileId}/versions/${versionId}/restore`)
  return data
}

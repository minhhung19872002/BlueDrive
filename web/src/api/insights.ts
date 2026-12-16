import { api } from './client'
import { cleanParams } from './http'
import type { Paged } from '@/types/common'
import type { ActivityDto, AuditAction, WorkspaceActivityParams, WorkspaceSummary, WorkspaceSummaryParams } from '@/types/collab'

/** Group workspace summary (#29): contribution per member + filterable file list. */
export async function getWorkspaceSummary(workspaceId: string, params: WorkspaceSummaryParams): Promise<WorkspaceSummary> {
  const { data } = await api.get<WorkspaceSummary>(`/workspaces/${workspaceId}/summary`, { params: cleanParams(params) })
  return data
}

/** Editing history of a group workspace (#31). */
export async function getWorkspaceActivity(workspaceId: string, params: WorkspaceActivityParams): Promise<Paged<ActivityDto>> {
  const { data } = await api.get<Paged<ActivityDto>>(`/workspaces/${workspaceId}/activity`, { params: cleanParams(params) })
  return data
}

/** One line of a file's own activity (OD-139): who did what, when, under the name the file had then. */
export interface FileActivity {
  id: number
  occurredAt: string
  userId: string | null
  fullName: string | null
  action: AuditAction
  resourceName: string | null
}

export async function getFileActivity(fileId: string, page: number, pageSize: number): Promise<Paged<FileActivity>> {
  const { data } = await api.get<Paged<FileActivity>>(`/files/${fileId}/activity`, { params: { page, pageSize } })
  return data
}

/** OD-176: what other people did lately to one's own files (last 30 days). */
export async function getMyActivity(take = 8): Promise<ActivityDto[]> {
  const { data } = await api.get<ActivityDto[]>('/me/activity', { params: { take } })
  return data
}

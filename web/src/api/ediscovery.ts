import { api } from './client'
import type { UserLookupDto } from '@/types/admin'
import type { JobStatus } from '@/types/ops'

/** OD-182: eDiscovery cases — search, hold and export the files of everyone in the organisation. */
export interface CaseQuery {
  /** One alternative per line. */
  keywords?: string | null
  userIds: string[]
  workspaceIds: string[]
  from?: string | null
  to?: string | null
  extensions: string[]
  includeDeleted: boolean
}

export interface CaseListItem {
  id: string
  name: string
  description: string
  createdAt: string
  createdByName?: string | null
  closedAt?: string | null
  activeHolds: number
}

export interface CaseRef {
  id: string
  name: string
}

export interface CaseHold {
  id: string
  scopeKind: 'workspace' | 'folder' | 'user'
  scopeName: string
  createdAt: string
  releasedAt?: string | null
}

export interface CaseExport {
  id: string
  status: JobStatus
  progress: number
  fileName?: string | null
  error?: string | null
  includeVersions: boolean
  createdAt: string
  finishedAt?: string | null
  requestedByName?: string | null
  mine: boolean
}

export interface CaseDetail {
  id: string
  name: string
  description: string
  query: CaseQuery
  users: UserLookupDto[]
  workspaces: CaseRef[]
  createdAt: string
  createdByName?: string | null
  closedAt?: string | null
  closedByName?: string | null
  holds: CaseHold[]
  exports: CaseExport[]
}

export interface CaseHit {
  fileId: string
  name: string
  path: string
  workspaceName: string
  ownerName?: string | null
  modifiedByName?: string | null
  sizeBytes: number
  createdAt: string
  modifiedAt: string
  location: 'live' | 'trash' | 'preserved'
}

export interface CaseResults {
  items: CaseHit[]
  total: number
  totalBytes: number
  page: number
  pageSize: number
}

export interface SaveCase {
  name: string
  description?: string
  query?: CaseQuery
}

export async function listCases(): Promise<CaseListItem[]> {
  const { data } = await api.get<CaseListItem[]>('/admin/ediscovery/cases')
  return data
}

export async function getCase(id: string): Promise<CaseDetail> {
  const { data } = await api.get<CaseDetail>(`/admin/ediscovery/cases/${id}`)
  return data
}

export async function createCase(body: SaveCase): Promise<{ id: string }> {
  const { data } = await api.post<{ id: string }>('/admin/ediscovery/cases', body)
  return data
}

export async function saveCase(id: string, body: SaveCase): Promise<void> {
  await api.put(`/admin/ediscovery/cases/${id}`, body)
}

export async function searchCase(id: string, page: number, pageSize: number): Promise<CaseResults> {
  const { data } = await api.get<CaseResults>(`/admin/ediscovery/cases/${id}/results`, { params: { page, pageSize } })
  return data
}

export async function holdCase(id: string): Promise<{ placed: number }> {
  const { data } = await api.post<{ placed: number }>(`/admin/ediscovery/cases/${id}/hold`)
  return data
}

export async function exportCase(id: string, includeVersions: boolean): Promise<void> {
  await api.post(`/admin/ediscovery/cases/${id}/exports`, { includeVersions })
}

export async function setCaseClosed(id: string, closed: boolean): Promise<void> {
  await api.post(`/admin/ediscovery/cases/${id}/${closed ? 'close' : 'reopen'}`)
}

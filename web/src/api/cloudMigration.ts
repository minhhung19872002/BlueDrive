import { api } from './client'
import { downloadFile } from './http'

/** Google Workspace, Dropbox and Box → BlueDrive (docs/chuyen-tu-dam-may-khac.md). */
export type CloudProvider = 'google' | 'dropbox' | 'box'
export type CloudStatus = 'created' | 'dry_running' | 'dry_run_done' | 'running' | 'completed' | 'failed'

export interface CloudConnection {
  id: string
  name: string
  provider: CloudProvider
  account: string
  hasCredential: boolean
  createdAt: string
  checkedAt?: string | null
  checkError?: string | null
}

export interface CloudCredential {
  serviceAccountJson?: string
  adminEmail?: string
  clientId?: string
  clientSecret?: string
  refreshToken?: string
  enterpriseId?: string
}

export interface CloudSharedDrive {
  id: string
  name: string
}

export interface CloudMapping {
  source: string
  shared: boolean
  sourceName?: string | null
  targetEmail?: string | null
  targetWorkspaceId?: string | null
}

export interface CloudRunStats {
  folders: number
  files: number
  bytes: number
  updated: number
  unchanged: number
  renamed: number
  skipped: number
  failed: number
  shared: number
  versions: number
}

export interface CloudMoveOptions {
  sharing: boolean
  versions: number
}

export interface CloudRunResult {
  startedAt: string
  finishedAt: string
  totals: CloudRunStats
  sources: { source: string; target: string; stats: CloudRunStats; problems: string[] }[]
}

export interface CloudMigration {
  id: string
  connectionId: string
  provider: CloudProvider
  name: string
  status: CloudStatus
  mappings: CloudMapping[]
  progress: number
  error?: string | null
  createdAt: string
  updatedAt: string
  finishedAt?: string | null
  dryRun?: CloudRunResult | null
  lastRun?: CloudRunResult | null
  options?: CloudMoveOptions
}

export const listCloudConnections = async () => (await api.get<CloudConnection[]>('/migrations/cloud/connections')).data
export const saveCloudConnection = async (id: string | null, body: { name: string; provider: CloudProvider; credential: CloudCredential | null }) =>
  (id ? await api.put<CloudConnection>(`/migrations/cloud/connections/${id}`, body) : await api.post<CloudConnection>('/migrations/cloud/connections', body)).data
export const checkCloudConnection = async (id: string) => (await api.post<CloudConnection>(`/migrations/cloud/connections/${id}/check`)).data
export const removeCloudCredential = async (id: string) => (await api.delete<CloudConnection>(`/migrations/cloud/connections/${id}/credential`)).data
export const deleteCloudConnection = async (id: string) => void (await api.delete(`/migrations/cloud/connections/${id}`))
export const listCloudSharedDrives = async (id: string) => (await api.get<CloudSharedDrive[]>(`/migrations/cloud/connections/${id}/shared-drives`)).data
export const listCloudMigrations = async () => (await api.get<CloudMigration[]>('/migrations/cloud')).data
export const createCloudMigration = async (body: { connectionId: string; name: string; mappings: CloudMapping[]; options: CloudMoveOptions }) => (await api.post<CloudMigration>('/migrations/cloud', body)).data
export const startCloudMigration = async (id: string, dryRun: boolean) => (await api.post<CloudMigration>(`/migrations/cloud/${id}/${dryRun ? 'dry-run' : 'run'}`)).data
export const exportCloudReport = (id: string) => downloadFile(`/migrations/cloud/${id}/report/export`, { format: 'xlsx' }, 'doi-chieu-chuyen-du-lieu.xlsx')

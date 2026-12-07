import { api } from './client'
import { downloadFile } from './http'

/** Microsoft 365 → BlueDrive / BlueSite migration (docs/chuyen-tu-microsoft365.md). */
export interface M365Check {
  signedIn: boolean
  signInError?: string | null
  canReadUsers: boolean
  canListSites: boolean
  detail?: string | null
}

export interface M365Connection {
  id: string
  name: string
  directoryId: string
  clientId: string
  hasSecret: boolean
  hasCertificate: boolean
  certificateThumbprint: string | null
  certificateExpiresAt: string | null
  secretExpiresAt?: string | null
  createdAt: string
  checkedAt?: string | null
  check?: M365Check | null
}

export interface M365ConnectionInput {
  name: string
  directoryId: string
  clientId: string
  secret?: string | null
  secretExpiresAt?: string | null
}

export interface M365SiteRef {
  id: string
  url: string
  name: string
  targetSiteId?: string | null
}

export type M365Status = 'created' | 'scanning' | 'scanned' | 'dry_running' | 'dry_run_done' | 'running' | 'completed' | 'failed'

export interface M365Inventory {
  scannedAt: string
  sites: {
    id: string
    name: string
    url: string
    drives: { id: string; name: string; files: number; folders: number; bytes: number }[]
    lists: { id: string; name: string; template: string; items: number }[]
    pages: number
    news: number
    errors: string[]
  }[]
  oneDrives: { upn: string; driveId?: string | null; files: number; folders: number; bytes: number; targetUserId?: string | null; error?: string | null }[]
  people: { total: number; matched: number; unmatched: string[]; error?: string | null }
  throttled: number
}

export interface M365Migration {
  id: string
  connectionId: string
  name: string
  status: M365Status
  scope: { sites: M365SiteRef[]; oneDrives: string[] }
  options: { versions: number; permissions: boolean }
  progress: number
  error?: string | null
  createdAt: string
  updatedAt: string
  finishedAt?: string | null
  inventory?: M365Inventory | null
}

export interface M365RunStats {
  folders: number
  files: number
  bytes: number
  versions: number
  unchanged: number
  updated: number
  renamed: number
  failed: number
  deletedAtSource: number
  hashMismatches: number
  rangeRetries: number
  columns: number
  items: number
  attachments: number
  pages: number
  news: number
}

export interface M365RunResult {
  dryRun: boolean
  startedAt: string
  finishedAt: string
  totals: M365RunStats
  sources: { kind: string; name: string; target: string; stats: M365RunStats; problems: string[] }[]
  notes: string[]
  throttled: number
}

export interface M365Report {
  migration: M365Migration
  dryRun?: M365RunResult | null
  lastRun?: M365RunResult | null
  counts: { kind: string; status: string; count: number; bytes: number }[]
  issues: { kind: string; path: string; status: string; note?: string | null; sourceHash?: string | null; targetHash?: string | null; targetId?: string | null }[]
  issueTotal: number
}

const base = '/migrations/m365'

export const listM365Connections = () => api.get<M365Connection[]>(`${base}/connections`).then((r) => r.data)
export const createM365Connection = (input: M365ConnectionInput) => api.post<M365Connection>(`${base}/connections`, input).then((r) => r.data)
export const updateM365Connection = (id: string, input: M365ConnectionInput) => api.put<M365Connection>(`${base}/connections/${id}`, input).then((r) => r.data)
export const createM365Certificate = (id: string, months: number) =>
  api.post<M365Connection>(`${base}/connections/${id}/certificate`, null, { params: { months } }).then((r) => r.data)
export const downloadM365Certificate = (id: string) => downloadFile(`${base}/connections/${id}/certificate.cer`, {}, 'bluedrive-m365.cer')
export const removeM365Secret = (id: string) => api.delete<M365Connection>(`${base}/connections/${id}/secret`).then((r) => r.data)
export const deleteM365Connection = (id: string) => api.delete(`${base}/connections/${id}`)
export const checkM365Connection = (id: string) => api.post<M365Connection>(`${base}/connections/${id}/check`).then((r) => r.data)

export const listM365Migrations = () => api.get<M365Migration[]>(base).then((r) => r.data)
export const getM365Migration = (id: string) => api.get<M365Migration>(`${base}/${id}`).then((r) => r.data)
export const createM365Migration = (input: { connectionId: string; name: string; siteUrls: string[]; oneDrives: string[]; options: { versions: number; permissions: boolean } }) =>
  api.post<M365Migration>(base, input).then((r) => r.data)
export const scanM365Migration = (id: string) => api.post<M365Migration>(`${base}/${id}/scan`).then((r) => r.data)
export const dryRunM365Migration = (id: string) => api.post<M365Migration>(`${base}/${id}/dry-run`).then((r) => r.data)
export const runM365Migration = (id: string) => api.post<M365Migration>(`${base}/${id}/run`).then((r) => r.data)
export const getM365Report = (id: string) => api.get<M365Report>(`${base}/${id}/report`).then((r) => r.data)
export const exportM365Report = (id: string) => downloadFile(`${base}/${id}/report/export`, { format: 'xlsx' }, 'doi-chieu-m365.xlsx')

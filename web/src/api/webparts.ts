import { api } from './client'

export type CustomWebPartStatus = 'pending' | 'approved' | 'rejected' | 'disabled'

export interface CustomWebPartProperty {
  key: string
  label: string
  type: 'text' | 'number' | 'boolean'
}

export interface CustomWebPartManifest {
  id: string
  name: string
  description?: string | null
  version: string
  scopes?: string[]
  properties?: CustomWebPartProperty[]
  height?: number
}

export interface CustomWebPart {
  id: string
  key: string
  name: string
  description?: string | null
  version: string
  scopes: string[]
  properties: CustomWebPartProperty[]
  height: number
  status: CustomWebPartStatus
  createdAt: string
  submittedBy?: string | null
  decidedBy?: string | null
  decidedAt?: string | null
  decisionNote?: string | null
  sizeBytes: number
}

export interface WebPartSession {
  webPartId: string
  version: string
  frameUrl: string
  token: string
  expiresAt: string
  scopes: string[]
  height: number
}

export const APP_SCOPES = ['sites.read', 'pages.read', 'lists.read', 'lists.write', 'lists.manage'] as const

/** BlueID app roles of a tenant application and the public API scopes they open (BlueIdApp.Scopes on the server). */
export const BLUEID_APP_ROLES: { role: string; scopes: (typeof APP_SCOPES)[number][] }[] = [
  { role: 'Site.Read.All', scopes: ['sites.read', 'pages.read', 'lists.read'] },
  { role: 'Lists.ReadWrite.All', scopes: ['sites.read', 'lists.read', 'lists.write'] },
  { role: 'Site.ReadWrite.All', scopes: ['sites.read', 'pages.read', 'lists.read', 'lists.write', 'lists.manage'] },
]

export const listCustomWebParts = (all = false) => api.get<CustomWebPart[]>('/webparts', { params: { all } }).then((r) => r.data)
export const submitCustomWebPart = (manifest: CustomWebPartManifest, html: string) => api.post<{ id: string }>('/webparts', { manifest, html }).then((r) => r.data)
export const decideCustomWebPart = (id: string, status: CustomWebPartStatus, note?: string) => api.put(`/webparts/${id}/decision`, { status, note })
export const startWebPartSession = (key: string, siteId: string, pageId?: string) =>
  api.post<WebPartSession>('/webparts/session', { key, siteId, pageId }).then((r) => r.data)

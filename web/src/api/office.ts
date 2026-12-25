import { api } from './client'
import { publicApi } from './publicShare'
import type { UploadResult } from '@/types/drive'
import type { CreateDocumentRequest, OfficeEditorConfig } from '@/types/collab'

/** Editor config for the current version (edit mode when allowed; `view` forces read-only). */
export async function getOfficeConfig(fileId: string, view = false, version?: string | null): Promise<OfficeEditorConfig> {
  const params = { ...(view ? { view: true } : {}), ...(version ? { version } : {}) }
  const { data } = await api.get<OfficeEditorConfig>(`/office/config/${fileId}`, { params })
  return data
}

/** Editor config for a public share link: read-only, or editing when the link allows it (signed-in visitors edit as themselves). */
export async function getPublicOfficeConfig(token: string, access: string, fileId?: string | null): Promise<OfficeEditorConfig> {
  const params: Record<string, string> = { access }
  if (fileId) params.fileId = fileId
  const { data } = await publicApi.get<OfficeEditorConfig>(`/office/public-config/${encodeURIComponent(token)}`, { params })
  return data
}

/** New blank Word / Excel / PowerPoint / text document. */
export async function createDocument(body: CreateDocumentRequest): Promise<UploadResult> {
  const { data } = await api.post<UploadResult>('/office/new', body)
  return data
}

/** Opening a file in BlueOffice through WOPI (BlueOffice docs/wopi-bluedrive.md). */
export interface BlueOfficeLaunch {
  app: string
  action: string
  actionUrl: string
  accessToken: string
  /** Milliseconds since 1970 (UTC) when the token ends. */
  accessTokenTtl: number
}

/** OD-130: the address Word, Excel or PowerPoint on the computer opens the file by, and saves it back to. */
export interface DesktopLink {
  uri: string
  canEdit: boolean
  expiresAt: string
}

export const createDesktopLink = (fileId: string) => api.post<DesktopLink>(`/files/${fileId}/desktop-link`).then((r) => r.data)

/** Extensions BlueOffice opens, edits, and creates (editnew); all empty when BlueOffice is off. */
export interface BlueOfficeExtensions {
  open: string[]
  edit: string[]
  create: string[]
  /** The organisation opens these types in BlueOffice instead of the built-in editor. */
  preferred: boolean
}

export const listBlueOfficeExtensions = () => api.get<BlueOfficeExtensions>('/wopi/extensions').then((r) => r.data)

export const launchBlueOffice = (fileId: string, action?: 'view') =>
  api.post<BlueOfficeLaunch>(`/files/${fileId}/office`, null, { params: action ? { action } : {} }).then((r) => r.data)

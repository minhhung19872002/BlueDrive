import axios from 'axios'
import type { FileRequestInfo, PublicAccessGrant, PublicFolderListing, PublicShareInfo } from '@/types/sharing'
import { API_BASE_URL } from './client'
import { CSRF_HEADER } from './identity'

/**
 * Client for the anonymous /public/s/{token} endpoints. The session cookie goes along when the visitor is signed in (links that require
 * sign-in); unlike the main client a 401 never sends the browser to BlueID — the page offers the sign-in instead.
 */
export const publicApi = axios.create({ baseURL: API_BASE_URL })

publicApi.interceptors.request.use((config) => {
  config.headers.set(CSRF_HEADER, '1')
  return config
})

const base = (token: string) => `/public/s/${encodeURIComponent(token)}`

/** `access`: what an earlier opening gave, for a link opened with a code. */
export async function getPublicShare(token: string, access?: string): Promise<PublicShareInfo> {
  const { data } = await publicApi.get<PublicShareInfo>(base(token), { params: { access } })
  return data
}

export async function openPublicShare(token: string): Promise<PublicAccessGrant> {
  const { data } = await publicApi.post<PublicAccessGrant>(`${base(token)}/open`, {})
  return data
}

/** A link shared with an email address: asks for a code there (the answer never says whether the address is on the list). */
export async function sendLinkCode(token: string, email: string): Promise<void> {
  await publicApi.post(`${base(token)}/code`, { email })
}

export async function verifyLinkCode(token: string, email: string, code: string): Promise<PublicAccessGrant> {
  const { data } = await publicApi.post<PublicAccessGrant>(`${base(token)}/verify`, { email, code })
  return data
}

export async function listPublicItems(token: string, access: string, folderId?: string | null): Promise<PublicFolderListing> {
  const params: Record<string, string> = { access }
  if (folderId) params.folderId = folderId
  const { data } = await publicApi.get<PublicFolderListing>(`${base(token)}/items`, { params })
  return data
}

export async function getFileRequest(token: string): Promise<FileRequestInfo> {
  const { data } = await publicApi.get<FileRequestInfo>(`${base(token)}/request`)
  return data
}

/** Sends one file to a file request; the answer is only the name it was saved under. */
export async function sendToFileRequest(token: string, file: File, senderName: string, onProgress?: (percent: number) => void): Promise<{ name: string }> {
  const form = new FormData()
  form.append('file', file, file.name)
  form.append('senderName', senderName)
  const { data } = await publicApi.post<{ name: string }>(`${base(token)}/request/files`, form, {
    onUploadProgress: (e) => onProgress?.(e.total ? Math.round((e.loaded / e.total) * 100) : 0),
  })
  return data
}

/** This page is the one other sites frame (/embed/:token, OD-052). */
export const isEmbedded = () => window.location.pathname.startsWith('/embed/')

/** Direct URL of a shared file's content (Range-enabled). */
export function publicContentUrl(token: string, access: string, fileId?: string | null, download = false): string {
  const params = new URLSearchParams({ access })
  if (fileId) params.set('fileId', fileId)
  if (download) params.set('download', 'true')
  // The browser's PDF viewer is a frame in the frame: the answer must allow the other site as well.
  if (isEmbedded()) params.set('embed', 'true')
  return `${API_BASE_URL}${base(token)}/content?${params.toString()}`
}

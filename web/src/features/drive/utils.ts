import type { ApprovalStatus, DriveItem, ItemRef, ItemType, MediaType } from '@/types/drive'

/** Stable selection key of an item ("file:<id>" / "folder:<id>"). */
export const itemKey = (item: { type: ItemType; id: string; shortcutId?: string | null }): string =>
  item.shortcutId ? `shortcut:${item.shortcutId}` : `${item.type}:${item.id}`

export const toRef = (item: { type: ItemType; id: string }): ItemRef => ({ type: item.type, id: item.id })

export function parseKey(key: string): ItemRef {
  const [type, id] = key.split(':')
  return { type: type as ItemType, id }
}

/** MIME type of drag operations carrying BlueDrive items (internal move). */
export const DRAG_MIME = 'application/x-bluedrive-items'

/** Explorer URL of a folder (personal workspace → "Tài liệu của tôi", otherwise the group page). */
export function folderUrl(workspaceId: string, folderId: string | null, personalWorkspaceId: string | null | undefined): string {
  const base = workspaceId === personalWorkspaceId ? '/my-drive' : `/workspaces/${workspaceId}`
  return folderId ? `${base}?folder=${folderId}` : base
}

export type PreviewKind = 'image' | 'video' | 'audio' | 'pdf' | 'text' | 'model' | 'none'

const TEXT_EXTENSIONS = ['txt', 'csv', 'log', 'md', 'json']
/** Source files shown as text with syntax colours (OD-125): extension → highlight.js language (all in `highlight.js/lib/common`). */
const CODE_LANGUAGES: Record<string, string> = {
  js: 'javascript', jsx: 'javascript', mjs: 'javascript', cjs: 'javascript', ts: 'typescript', tsx: 'typescript',
  json: 'json', md: 'markdown', py: 'python', cs: 'csharp', vb: 'vbnet', java: 'java', kt: 'kotlin', go: 'go', rs: 'rust',
  c: 'c', h: 'c', cpp: 'cpp', hpp: 'cpp', cc: 'cpp', swift: 'swift', m: 'objectivec', php: 'php', rb: 'ruby', pl: 'perl',
  lua: 'lua', r: 'r', sql: 'sql', sh: 'bash', bash: 'bash', ps1: 'powershell', html: 'xml', htm: 'xml', xml: 'xml', svg: 'xml',
  css: 'css', scss: 'scss', less: 'less', yml: 'yaml', yaml: 'yaml', ini: 'ini', toml: 'ini', cfg: 'ini', diff: 'diff',
  patch: 'diff', graphql: 'graphql', gql: 'graphql', csproj: 'xml', props: 'xml', mk: 'makefile', dockerfile: 'dockerfile',
}

/** The highlight.js language of a file name, or null for plain text. */
export function codeLanguage(fileName: string): string | null {
  const lower = fileName.toLowerCase()
  if (lower === 'dockerfile' || lower.endsWith('.dockerfile')) return 'dockerfile'
  if (lower === 'makefile') return 'makefile'
  const dot = lower.lastIndexOf('.')
  return dot < 0 ? null : (CODE_LANGUAGES[lower.slice(dot + 1)] ?? null)
}
/** 3D models shown in the viewer (OD-124); a .gltf only when it holds its buffers and textures itself. */
const MODEL_EXTENSIONS = ['glb', 'gltf', 'stl', 'obj']

/** How a file can be previewed in the browser (by MIME type first, then media type / extension). */
export function previewKind(mimeType: string | null | undefined, mediaType: MediaType | null | undefined, extension?: string | null): PreviewKind {
  const mime = (mimeType ?? '').toLowerCase()
  const ext = (extension ?? '').toLowerCase().replace(/^\./, '')
  if (MODEL_EXTENSIONS.includes(ext)) return 'model'
  if (mime.startsWith('image/') && !['image/tiff', 'image/heic', 'image/heif', 'image/vnd.adobe.photoshop'].includes(mime)) return 'image'
  if (mime.startsWith('video/')) return 'video'
  if (mime.startsWith('audio/')) return 'audio'
  if (mime === 'application/pdf' || mediaType === 'pdf') return 'pdf'
  if (mime.startsWith('text/plain') || mime === 'text/csv' || mime === 'application/json' || TEXT_EXTENSIONS.includes(ext) || ext in CODE_LANGUAGES) return 'text'
  return 'none'
}

/** Display name: prefer the title when set. */
export function displayName(item: Pick<DriveItem, 'name' | 'title'>): string {
  return item.title?.trim() ? item.title : item.name
}

/** Media type → i18n key. */
export const mediaTypeKey = (m: MediaType) => `mediaType.${m}`

export const APPROVAL_COLORS: Record<ApprovalStatus, string> = {
  draft: 'default',
  pending: 'orange',
  approved: 'green',
  rejected: 'red',
}

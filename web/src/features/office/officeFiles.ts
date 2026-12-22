/** Extensions handled by the online editor (must match OnlyOfficeProvider on the server). */
const EDITABLE = new Set(['docx', 'xlsx', 'pptx', 'txt', 'odt', 'ods', 'odp', 'csv', 'rtf', 'pdf'])
// Macro-enabled files are only shown online (macros never run in the browser); edit them in desktop Office.
const VIEW_ONLY = new Set(['doc', 'xls', 'ppt', 'epub', 'docm', 'xlsm', 'pptm'])

const norm = (ext: string | null | undefined) => (ext ?? '').toLowerCase().replace(/^\./, '')

/** The file can be modified in the online editor. */
export const isOfficeEditable = (ext: string | null | undefined): boolean => EDITABLE.has(norm(ext))

/** The file can be opened (at least read-only) in the online editor. */
export const isOfficeFile = (ext: string | null | undefined): boolean => EDITABLE.has(norm(ext)) || VIEW_ONLY.has(norm(ext))

/** Office documents that the built-in previewer cannot render (PDF / text keep the native preview on public pages). */
export const needsOfficeViewer = (ext: string | null | undefined): boolean => isOfficeFile(ext) && !['pdf', 'txt', 'csv'].includes(norm(ext))

const DESKTOP_APPS: Record<string, string> = {
  doc: 'Word', docx: 'Word', docm: 'Word', dotx: 'Word', rtf: 'Word', odt: 'Word',
  xls: 'Excel', xlsx: 'Excel', xlsm: 'Excel', xlsb: 'Excel', xltx: 'Excel', ods: 'Excel', csv: 'Excel',
  ppt: 'PowerPoint', pptx: 'PowerPoint', pptm: 'PowerPoint', ppsx: 'PowerPoint', potx: 'PowerPoint', odp: 'PowerPoint',
}

/**
 * The Office program on a computer that opens the file from its address (must match OfficeApps on the server); null for other files
 * and on phones and tablets, where the program cannot be handed an address.
 */
export function desktopAppOf(ext: string | null | undefined): string | null {
  if (/Android|iPhone|iPad|Linux|CrOS/i.test(navigator.userAgent) || (/Macintosh/.test(navigator.userAgent) && navigator.maxTouchPoints > 1)) return null
  return DESKTOP_APPS[norm(ext)] ?? null
}

/**
 * Editor route of a file. Editable formats open in edit mode (the server still downgrades to view
 * without rights); `forceView` adds ?view=true.
 */
export function editorUrl(fileId: string, forceView = false): string {
  return forceView ? `/files/${fileId}/edit?view=true` : `/files/${fileId}/edit`
}

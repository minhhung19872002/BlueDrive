import { api } from './client'
import type { ColumnType } from './lists'

export interface TermSetSummary {
  id: string
  name: string
  description?: string | null
  labels?: Record<string, string> | null
  customSort: boolean
  termCount: number
}

export interface TermGroup {
  id: string
  name: string
  description?: string | null
  managerIds: string[]
  /** SP-240: they edit the group's term sets and terms. */
  contributorIds: string[]
  /** Managers and contributors with their names. */
  people: { id: string; kind: string; name: string }[]
  /** Edits the group's sets and terms. */
  canManage: boolean
  /** Changes the name, description and contributors (managers, site administrators). */
  canEditGroup: boolean
  /** Changes the managers (site administrators). */
  canEditManagers: boolean
  sets: TermSetSummary[]
  /** SP-239: the site of a site's own term group. */
  siteId?: string | null
}

export interface Term {
  id: string
  setId: string
  parentId?: string | null
  name: string
  labels?: Record<string, string> | null
  synonyms: string[]
  isDeprecated: boolean
  sourceTermId?: string | null
  sortOrder: number
  isActive: boolean
  /** Where the term leads in a site's managed navigation (SP-284). */
  navigationUrl?: string | null
}

export interface TermSet {
  set: TermSetSummary
  canManage: boolean
  terms: Term[]
}

export interface TermMatch {
  id: string
  label: string
  path: string
  isDeprecated: boolean
}

export interface CtColumn {
  key: string
  name: string
  type: ColumnType
  required?: boolean
  choices?: string[]
  termSetId?: string | null
  multi?: boolean
  currency?: string | null
  /** Calculated columns (S-601): a formula over the type's columns. */
  formula?: string | null
  resultType?: ColumnType | null
}

export interface ContentType {
  id: string
  scope: 'tenant' | 'hub' | 'site'
  scopeId?: string | null
  parentId?: string | null
  name: string
  description?: string | null
  columns: CtColumn[]
  inheritedColumns: CtColumn[]
  documentTemplateFileId?: string | null
  version: number
  publishedVersion: number
  canEdit: boolean
}

export interface ContentTypeLink {
  contentTypeId: string
  name: string
  syncedVersion: number
  publishedVersion: number
  isDefault: boolean
}

/** The organisation's term groups, and the site's own group when a site is given. */
export const termStore = async (siteId?: string) => (await api.get<TermGroup[]>('/term-store', { params: { siteId } })).data
/** SP-239: the site's own term group (made on first use by its owners). */
export const ensureSiteTermGroup = async (siteId: string) => (await api.post<{ id: string }>(`/sites/${siteId}/term-group`)).data.id
export const saveTermGroup = async (body: { name: string; description?: string | null; managerIds?: string[]; contributorIds?: string[] }, id?: string) =>
  id ? (await api.put<{ id: string }>(`/term-groups/${id}`, body)).data.id : (await api.post<{ id: string }>('/term-groups', body)).data.id
export const deleteTermGroup = async (id: string) => {
  await api.delete(`/term-groups/${id}`)
}
export const saveTermSet = async (body: { groupId: string; name: string; description?: string; labels?: Record<string, string>; customSort?: boolean }, id?: string) =>
  id ? (await api.put<{ id: string }>(`/term-sets/${id}`, body)).data.id : (await api.post<{ id: string }>('/term-sets', body)).data.id
/** SP-238: a new term set from a CSV in SharePoint's import layout. */
export const importTermSet = async (groupId: string, csv: string) =>
  (await api.post<{ setId: string; name: string; terms: number }>(`/term-groups/${groupId}/import`, { csv })).data
export const getTermSet = async (id: string) => (await api.get<TermSet>(`/term-sets/${id}`)).data
export const searchTerms = async (setId: string, query: string, language: string) =>
  (await api.get<TermMatch[]>(`/term-sets/${setId}/search`, { params: { query: query || undefined, language } })).data
export const saveTerm = async (setId: string, body: { parentId?: string | null; name: string; labels?: Record<string, string>; synonyms?: string[]; sortOrder?: number; isDeprecated?: boolean; navigationUrl?: string | null }, id?: string) =>
  id ? (await api.put<{ id: string }>(`/term-sets/${setId}/terms/${id}`, body)).data.id : (await api.post<{ id: string }>(`/term-sets/${setId}/terms`, body)).data.id
export const reuseTerm = async (setId: string, sourceTermId: string, parentId?: string | null) =>
  (await api.post<{ id: string }>(`/term-sets/${setId}/reuse`, { sourceTermId, parentId })).data.id
export const deleteTerm = async (id: string) => {
  await api.delete(`/terms/${id}`)
}

export const listContentTypes = async (siteId?: string) => (await api.get<ContentType[]>('/content-types', { params: { siteId } })).data
export const saveContentType = async (body: Omit<ContentType, 'id' | 'inheritedColumns' | 'version' | 'publishedVersion' | 'canEdit'>, id?: string) =>
  id ? (await api.put<{ id: string }>(`/content-types/${id}`, body)).data.id : (await api.post<{ id: string }>('/content-types', body)).data.id
export const publishContentType = async (id: string) => (await api.post<{ pending: number }>(`/content-types/${id}/publish`)).data.pending
export const deleteContentType = async (id: string) => {
  await api.delete(`/content-types/${id}`)
}
export const linkedContentTypes = async (containerId: string, kind: 'list' | 'library', workspaceId?: string) =>
  (await api.get<ContentTypeLink[]>(`/containers/${containerId}/content-types`, { params: { kind, workspaceId } })).data
export const attachContentType = async (containerId: string, body: { contentTypeId: string; kind: 'list' | 'library'; workspaceId?: string; isDefault?: boolean }) =>
  (await api.post<{ note?: string | null }>(`/containers/${containerId}/content-types`, body)).data.note
export const detachContentType = async (containerId: string, typeId: string) => {
  await api.delete(`/containers/${containerId}/content-types/${typeId}`)
}

/** SP-246: a site column — one column definition added to many lists and libraries. */
export interface SiteColumn {
  id: string
  scope: 'tenant' | 'hub' | 'site'
  scopeId?: string | null
  group: string
  column: CtColumn
  /** Lists and libraries using it. */
  used: number
  canEdit: boolean
}

export const listSiteColumns = async (siteId?: string) => (await api.get<SiteColumn[]>('/site-columns', { params: { siteId } })).data
export const saveSiteColumn = async (
  body: { scope: SiteColumn['scope']; scopeId?: string | null; group?: string | null; column: CtColumn; pushToLists?: boolean },
  id?: string,
) => (id ? (await api.put<{ id: string }>(`/site-columns/${id}`, body)).data.id : (await api.post<{ id: string }>('/site-columns', body)).data.id)
export const deleteSiteColumn = async (id: string) => {
  await api.delete(`/site-columns/${id}`)
}
/** Site columns a list or library can still add. */
export const availableSiteColumns = async (containerId: string, kind: 'list' | 'library', workspaceId?: string) =>
  (await api.get<SiteColumn[]>(`/containers/${containerId}/site-columns`, { params: { kind, workspaceId } })).data
export const addSiteColumn = async (containerId: string, body: { siteColumnId: string; kind: 'list' | 'library'; workspaceId?: string }) =>
  (await api.post<{ id: string }>(`/containers/${containerId}/site-columns`, body)).data.id

export const createTranslation = async (pageId: string, language: string, translatorId?: string) =>
  (await api.post<{ id: string }>(`/pages/${pageId}/translations`, { language, translatorId })).data.id
export const updateTranslation = async (pageId: string, status: 'not_started' | 'in_progress' | 'done' | 'needs_update', translatorId?: string | null) => {
  await api.put(`/pages/${pageId}/translation`, { status, translatorId })
}
export const setPageAudiences = async (pageId: string, audiences: string[]) => {
  await api.put(`/pages/${pageId}/audiences`, { audiences })
}

/** A term and every term below it (metadata navigation shows a node's whole branch). */
export function branch(terms: Term[], id: string): string[] {
  const out = [id]
  for (let i = 0; i < out.length; i++) terms.filter((t) => t.parentId === out[i]).forEach((t) => out.push(t.id))
  return out
}

export function termLabel(t: Term, lang: string): string {
  return t.labels?.[lang] || t.name
}

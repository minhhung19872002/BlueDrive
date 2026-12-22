import { api } from './client'
import { cleanParams } from './http'

export type PageLayout = 'article' | 'home' | 'blank' | 'app'
export type PageStatus = 'draft' | 'published' | 'scheduled' | 'pending_approval'
export type SectionLayout = 'one' | 'two' | 'three' | 'oneThirdLeft' | 'oneThirdRight' | 'fullWidth' | 'flexible'

/** A web part's place in a flexible section, in cells of its 12 columns (SP-065). */
export interface GridBox {
  x: number
  y: number
  w: number
  h: number
}

export interface WebPart {
  id: string
  type: string
  props: Record<string, unknown>
  audiences?: string[]
  /** In a flexible section only. */
  grid?: GridBox
}

export interface PageSection {
  id: string
  layout: SectionLayout
  vertical?: boolean
  background?: { kind: 'none' | 'neutral' | 'soft' | 'strong' | 'image'; imageFileId?: string; overlay?: number }
  collapsible?: { enabled: boolean; title?: string; expanded?: boolean; showDivider?: boolean }
  audiences?: string[]
  columns: { webParts: WebPart[] }[]
}

export interface TitleArea {
  style: 'image' | 'plain' | 'colorBlock' | 'overlap'
  imageFileId?: string
  focalX?: number
  focalY?: number
  alignment?: 'left' | 'center'
  showAuthor?: boolean
  authorUserId?: string
  authorName?: string
  showPublishedDate?: boolean
  topicHeader?: string
  showTopicHeader?: boolean
  hidden?: boolean
}

export interface PageContent {
  schemaVersion: number
  titleArea?: TitleArea
  sections: PageSection[]
}

export interface PageSummary {
  id: string
  siteId: string
  slug: string
  title: string
  description?: string | null
  layout: PageLayout
  status: PageStatus
  isNews: boolean
  isTemplate: boolean
  isHome: boolean
  language: string
  publishedAt?: string | null
  modifiedAt: string
  authorName?: string | null
  version: string
  editingBy?: string | null
  scheduledAt?: string | null
  /** S-201: only its author sees it until it is first published. */
  privateDraft?: boolean
}

export interface PageRights {
  edit: boolean
  approve: boolean
  delete: boolean
  design: boolean
  viewAnalytics: boolean
  managePermissions: boolean
  unlock: boolean
  comment: boolean
}

export interface ApprovalStep {
  approvers: string[]
  decision?: 'approved' | 'rejected' | null
  decidedBy?: string | null
  decidedAt?: string | null
  comment?: string | null
}

export interface Page {
  summary: PageSummary
  content: PageContent
  showsDraft: boolean
  media: Record<string, string>
  rights: PageRights
  lock?: { userId: string; name: string; since: string; mine: boolean } | null
  likes: number
  likedByMe: boolean
  comments: number
  views: number
  savedForLater: boolean
  commentsEnabled: boolean
  properties: Record<string, unknown>
  thumbnailFileId?: string | null
  approval?: { id: string; status: string; currentStep: number; steps: ApprovalStep[]; publishAt?: string | null; canDecide: boolean; requestedBy: string } | null
  publishedVersion?: string | null
  hasUnpublishedChanges: boolean
  siteAlias: string
}

export interface PageVersion {
  id: string
  version: string
  title: string
  createdBy?: string | null
  createdByName?: string | null
  createdAt: string
  comment?: string | null
  isPublished: boolean
}

export interface PageDiff {
  from: string
  to: string
  titleChanged: boolean
  fromTitle: string
  toTitle: string
  changes: { webPartId: string; type: string; kind: 'added' | 'removed' | 'changed'; before?: string | null; after?: string | null }[]
}

export interface PageComment {
  id: string
  parentId?: string | null
  content: string
  authorId?: string | null
  authorName: string
  createdAt: string
  isEdited: boolean
  isDeleted: boolean
  canEdit: boolean
}

export interface RecentDocument {
  id: string
  name: string
  extension: string
  mediaType: string
  modifiedAt: string
  modifiedBy?: string | null
  thumbnailUrl?: string | null
}

export interface ApprovalFlow {
  enabled: boolean
  steps: { approverIds: string[] }[]
}

export const pageKeys = {
  all: ['pages'] as const,
  list: (siteId: string, kind: string, query?: string) => ['pages', 'list', siteId, kind, query ?? ''] as const,
  page: (id: string, mode: string) => ['pages', 'page', id, mode] as const,
  versions: (id: string) => ['pages', 'versions', id] as const,
  comments: (id: string) => ['pages', 'comments', id] as const,
  recent: (siteId: string, count: number) => ['pages', 'recent-docs', siteId, count] as const,
  flow: (siteId: string) => ['pages', 'flow', siteId] as const,
  saved: ['pages', 'saved'] as const,
}

export async function listPages(siteId: string, opts: { query?: string; news?: boolean; templates?: boolean; deleted?: boolean } = {}): Promise<PageSummary[]> {
  const { data } = await api.get<PageSummary[]>(`/sites/${siteId}/pages`, { params: cleanParams(opts) })
  return data
}

export async function createPage(siteId: string, body: { title: string; layout: PageLayout; templateId?: string; isNews?: boolean; privateDraft?: boolean }): Promise<PageSummary> {
  const { data } = await api.post<PageSummary>(`/sites/${siteId}/pages`, body)
  return data
}

export async function getPage(id: string, mode: 'view' | 'edit' = 'view'): Promise<Page> {
  const { data } = await api.get<Page>(`/pages/${id}`, { params: { mode } })
  return data
}

export async function getPageBySlug(siteId: string, slug: string, language?: string): Promise<Page> {
  const { data } = await api.get<Page>(`/sites/${siteId}/pages/by-slug/${encodeURIComponent(slug)}`, { params: cleanParams({ language }) })
  return data
}

export async function checkOutPage(id: string) {
  const { data } = await api.post(`/pages/${id}/checkout`)
  return data as { userId: string; name: string; since: string; mine: boolean }
}

export async function releasePage(id: string, force = false) {
  await api.delete(`/pages/${id}/checkout`, { params: { force } })
}

/** Saves the working copy; answers the content as the server cleaned it (Markdown rendered). With liveEpoch / liveSeq: the live session updates it contains. */
export async function autosavePage(
  id: string,
  body: { title?: string; description?: string | null; content: PageContent; liveEpoch?: number; liveSeq?: number },
): Promise<PageContent> {
  const { data } = await api.put<PageContent>(`/pages/${id}/content`, body)
  return data
}

export async function saveDraft(id: string, comment?: string): Promise<PageVersion> {
  const { data } = await api.post<PageVersion>(`/pages/${id}/save-draft`, { comment })
  return data
}

export async function publishPage(id: string, body: { comment?: string; scheduledAt?: string | null }): Promise<PageSummary> {
  const { data } = await api.post<PageSummary>(`/pages/${id}/publish`, body)
  return data
}

export async function unpublishPage(id: string) {
  await api.post(`/pages/${id}/unpublish`)
}

export async function discardPage(id: string) {
  await api.post(`/pages/${id}/discard`)
}

export async function listPageVersions(id: string): Promise<PageVersion[]> {
  const { data } = await api.get<PageVersion[]>(`/pages/${id}/versions`)
  return data
}

export async function comparePageVersions(id: string, from: string, to: string): Promise<PageDiff> {
  const { data } = await api.get<PageDiff>(`/pages/${id}/compare`, { params: { from, to } })
  return data
}

export async function restorePageVersion(id: string, versionId: string): Promise<PageVersion> {
  const { data } = await api.post<PageVersion>(`/pages/${id}/versions/${versionId}/restore`)
  return data
}

export async function updatePageDetails(
  id: string,
  body: { title: string; slug: string; description?: string | null; thumbnailFileId?: string | null; commentsEnabled: boolean; properties?: Record<string, unknown> },
) {
  await api.put(`/pages/${id}/details`, body)
}

export async function deletePage(id: string) {
  await api.delete(`/pages/${id}`)
}

export async function restorePage(id: string) {
  await api.post(`/pages/${id}/restore`)
}

export async function copyPage(id: string, targetSiteId: string, title: string): Promise<PageSummary> {
  const { data } = await api.post<PageSummary>(`/pages/${id}/copy`, { targetSiteId, title })
  return data
}

export async function setHomePage(id: string) {
  await api.post(`/pages/${id}/set-home`)
}

export async function savePageAsTemplate(id: string, title: string): Promise<PageSummary> {
  const { data } = await api.post<PageSummary>(`/pages/${id}/save-as-template`, { title })
  return data
}

export async function setPageNews(id: string, isNews: boolean) {
  await api.post(`/pages/${id}/news`, { isNews })
}

export async function emailPage(id: string, userIds: string[], message?: string): Promise<number> {
  const { data } = await api.post<number>(`/pages/${id}/email`, { userIds, message })
  return data
}

export async function decideApproval(approvalId: string, approve: boolean, comment?: string) {
  await api.post(`/pages/approvals/${approvalId}/decision`, { approve, comment })
}

export async function getApprovalFlow(siteId: string): Promise<ApprovalFlow> {
  const { data } = await api.get<ApprovalFlow>(`/sites/${siteId}/approval-flow`)
  return data
}

export async function saveApprovalFlow(siteId: string, flow: ApprovalFlow) {
  await api.put(`/sites/${siteId}/approval-flow`, flow)
}

export async function likePage(id: string, like: boolean): Promise<number> {
  const { data } = like ? await api.post<number>(`/pages/${id}/like`) : await api.delete<number>(`/pages/${id}/like`)
  return data
}

export async function listPageLikes(id: string): Promise<string[]> {
  const { data } = await api.get<string[]>(`/pages/${id}/likes`)
  return data
}

export async function listPageComments(id: string): Promise<PageComment[]> {
  const { data } = await api.get<PageComment[]>(`/pages/${id}/comments`)
  return data
}

export async function addPageComment(id: string, content: string, mentions: string[], parentId?: string): Promise<PageComment> {
  const { data } = await api.post<PageComment>(`/pages/${id}/comments`, { content, mentions, parentId })
  return data
}

/** Returns the view's id: the page screen reports the reading time with it when the reader leaves. */
export async function recordPageView(id: string, device: 'desktop' | 'mobile'): Promise<string> {
  const { data } = await api.post<{ id: string }>(`/pages/${id}/views`, { device })
  return data.id
}

export async function savePageForLater(id: string, save: boolean) {
  if (save) await api.post(`/pages/${id}/save-for-later`)
  else await api.delete(`/pages/${id}/save-for-later`)
}

export interface SavedForLaterItem {
  pageId: string
  title: string
  siteAlias: string
  siteTitle: string
  isNews: boolean
  savedAt: string
}

export async function listSavedForLater(): Promise<SavedForLaterItem[]> {
  const { data } = await api.get<SavedForLaterItem[]>('/pages/saved-for-later')
  return data
}

export async function recentDocuments(siteId: string, count: number): Promise<RecentDocument[]> {
  const { data } = await api.get<RecentDocument[]>(`/sites/${siteId}/webpart-data/recent-documents`, { params: { count } })
  return data
}

// ---------- live editing session (BlueSite Phase 11): the shared document's update log; changes of others come through /hubs/notifications

export interface LiveUpdate {
  seq: number
  data: string
}

export interface LiveState {
  epoch: number
  seq: number
  title: string
  content: PageContent
  updates: LiveUpdate[]
}

export async function joinLive(id: string): Promise<LiveState> {
  const { data } = await api.post<LiveState>(`/pages/${id}/live`)
  return data
}

/** One change (base64 Yjs update); 409 when the session started again. */
export async function pushLive(id: string, body: { epoch: number; data: string; origin: string }): Promise<{ seq: number; compact: boolean }> {
  const { data } = await api.post<{ seq: number; compact: boolean }>(`/pages/${id}/live/updates`, body)
  return data
}

export async function pullLive(id: string, epoch: number, after: number): Promise<LiveUpdate[]> {
  const { data } = await api.get<LiveUpdate[]>(`/pages/${id}/live/updates`, { params: { epoch, after } })
  return data
}

export async function compactLive(id: string, body: { epoch: number; upTo: number; data: string }) {
  await api.post(`/pages/${id}/live/compact`, body)
}

export async function sendAwareness(id: string, body: { epoch: number; data: string; origin: string }) {
  await api.post(`/pages/${id}/live/awareness`, body)
}

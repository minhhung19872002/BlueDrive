import { api } from './client'
import { cleanParams } from './http'

export type SiteType = 'team' | 'communication'
export type SitePrivacy = 'public' | 'private'
export type SiteLockState = 'none' | 'read_only' | 'no_access'
export type NavigationArea = 'site' | 'footer' | 'hub' | 'global'
export type NavigationTargetKind = 'url' | 'site' | 'page' | 'list' | 'library' | 'label'
export type HeaderLayout = 'minimal' | 'compact' | 'standard' | 'extended'

export interface SiteEntitlements {
  sites: boolean
  siteCreation: 'everyone' | 'approval' | 'admins'
  canCreateSites: boolean
  canAdministerSites: boolean
  /** The organisation's own BlueSite address; absent when its sites are part of BlueDrive's. */
  sitesUrl?: string | null
}

export interface ThemePalette {
  primary: string
  onPrimary: string
  accent: string
  background: string
  text: string
  soft: string
  neutral: string
  link: string
}

export interface SiteTheme {
  id: string
  name: string
  palette: ThemePalette
  isDark: boolean
  hidden: boolean
  isBuiltIn: boolean
}

export interface HeaderBackground {
  kind: 'none' | 'theme' | 'image'
  themeColor: 'neutral' | 'soft' | 'strong' | 'primary'
  imageFileId?: string | null
  overlay: number
  focalX: number
  focalY: number
}

export interface SiteHeader {
  layout: HeaderLayout
  background: HeaderBackground
  hideTitle: boolean
  navigation: { orientation: 'horizontal' | 'vertical'; style: 'cascading' | 'mega'; hidden: boolean }
}

export type SiteFontPackage = 'default' | 'serif_headings' | 'serif' | 'modern' | 'classic' | 'wide' | 'technical'

/** Fonts of a site (SP-025): a built-in package and/or font files of the organisation. */
export interface SiteFonts {
  package: SiteFontPackage
  headingFileId?: string | null
  bodyFileId?: string | null
  headingUrl?: string | null
  bodyUrl?: string | null
}

export interface SiteFooter {
  enabled: boolean
  layout: 'simple' | 'extended'
  displayName?: string | null
  logoFileId?: string | null
}

export interface SiteRegional {
  timeZone: string
  locale: string
  firstDayOfWeek: number
  workDays: number[]
  workStart: string
  workEnd: string
  time24: boolean
}

export interface SiteLanguages {
  default: string
  translations: string[]
  /** The site's title in its translation languages (language → title). */
  titles?: Record<string, string>
}

export interface NavigationNode {
  id: string
  title: string
  titleTranslations: Record<string, string>
  url?: string | null
  targetKind: NavigationTargetKind
  targetId?: string | null
  openInNewTab: boolean
  audiences: string[]
  children: NavigationNode[]
}

export interface NavigationNodeInput {
  title: string
  titleTranslations?: Record<string, string>
  url?: string | null
  targetKind: NavigationTargetKind
  targetId?: string | null
  openInNewTab: boolean
  audiences?: string[]
  children?: NavigationNodeInput[]
}

export interface SiteRights {
  manage: boolean
  design: boolean
  editPages: boolean
  manageLists: boolean
  viewAnalytics: boolean
  managePermissions: boolean
  administer: boolean
}

export interface HubInfo {
  id: string
  alias: string
  title: string
  parentHubId?: string | null
  navigation: NavigationNode[]
}

export interface Site {
  id: string
  hub?: HubInfo | null
  spaceId: string
  alias: string
  title: string
  description?: string | null
  type: SiteType
  privacy: SitePrivacy
  status: 'active' | 'archived' | 'deleted'
  lockState: SiteLockState
  isHub: boolean
  hubId?: string | null
  isHomeSite: boolean
  isOrgNewsSite: boolean
  homePageId?: string | null
  logoFileId?: string | null
  theme: SiteTheme
  header: SiteHeader
  footer: SiteFooter
  fonts?: SiteFonts | null
  regional: SiteRegional
  languages: SiteLanguages
  classificationLabelId?: string | null
  templateCode?: string | null
  usedBytes: number
  quotaBytes: number
  createdAt: string
  rights: SiteRights
  following: boolean
  navigation: NavigationNode[]
  footerNavigation: NavigationNode[]
  /** Managed navigation (SP-284): the links are the terms of this set. */
  navigationTermSetId?: string | null
  /** The hidden site of someone's personal lists (SP-231): only its lists are shown. */
  isPersonal: boolean
  pagesLibraryId: string
  assetsLibraryId?: string | null
  logoUrl?: string | null
  headerImageUrl?: string | null
  footerLogoUrl?: string | null
}

export interface SiteCard {
  id: string
  alias: string
  title: string
  description?: string | null
  type: SiteType
  logoFileId?: string | null
  themePalette: ThemePalette
  isHub: boolean
  hubId?: string | null
  createdAt: string
  lastVisitedAt?: string | null
  following: boolean
  logoUrl?: string | null
}

export interface SiteTemplate {
  id: string
  code: string
  name: string
  description: string
  type?: SiteType | null
  isBuiltIn: boolean
  version: number
  actions: unknown[]
}

export interface TemplateRunEntry {
  verb: string
  target?: string | null
  outcome: 'done' | 'skipped' | 'failed'
  message?: string | null
}

export interface TemplateRun {
  id: string
  templateId: string
  templateName: string
  version: number
  status: 'running' | 'succeeded' | 'failed'
  log: TemplateRunEntry[]
  createdAt: string
}

export interface SiteLibrary {
  id: string
  name: string
  isDefault: boolean
  folderId?: string | null
  itemCount: number
  sizeBytes: number
  modifiedAt?: string | null
}

export interface SiteContents {
  libraries: SiteLibrary[]
  pageCount: number
  usedBytes: number
  quotaBytes: number
  pagesLibraryId: string
  assetsLibraryId?: string | null
}

export interface CreateSiteRequest {
  type: SiteType
  title: string
  alias: string
  description?: string
  privacy: SitePrivacy
  templateCode?: string
  language: string
  timeZone?: string
  classificationLabelId?: string | null
  ownerIds?: string[]
  memberIds?: string[]
  reason?: string
}

export interface CreateSiteResult {
  siteId?: string | null
  alias?: string | null
  requestId?: string | null
}

export interface SiteRequest {
  id: string
  requesterId: string
  requesterName: string
  type: SiteType
  title: string
  alias: string
  description?: string | null
  reason?: string | null
  privacy: SitePrivacy
  templateCode?: string | null
  language: string
  timeZone: string
  status: 'pending' | 'approved' | 'rejected' | 'cancelled'
  createdAt: string
  decidedBy?: string | null
  decidedAt?: string | null
  decisionNote?: string | null
  siteId?: string | null
}

export async function getEntitlements(): Promise<SiteEntitlements> {
  const { data } = await api.get<SiteEntitlements>('/me/entitlements')
  return data
}

export async function listSites(kind: 'all' | 'followed' | 'frequent' | 'member' | 'suggested' = 'all', query?: string, filters?: { hubId?: string; type?: SiteType }): Promise<SiteCard[]> {
  const { data } = await api.get<SiteCard[]>('/sites', { params: { kind, query: query || undefined, hubId: filters?.hubId, type: filters?.type } })
  return data
}

export async function checkAlias(alias: string): Promise<{ alias: string; available: boolean; problem?: string | null }> {
  const { data } = await api.get('/sites/alias-check', { params: { alias } })
  return data
}

export async function createSite(body: CreateSiteRequest): Promise<CreateSiteResult> {
  const { data } = await api.post<CreateSiteResult>('/sites', body)
  return data
}

export interface SiteLookup {
  site?: Site | null
  redirectTo?: string | null
}

export async function getSiteByAlias(alias: string): Promise<SiteLookup> {
  const { data } = await api.get<SiteLookup>(`/sites/by-alias/${encodeURIComponent(alias)}`)
  return data
}

export async function updateSiteInfo(id: string, body: { title: string; description?: string | null; privacy: SitePrivacy; classificationLabelId?: string | null }) {
  await api.put(`/sites/${id}`, body)
}

export async function updateSiteLook(id: string, body: { themeId: string; logoFileId?: string | null; header: SiteHeader; footer: SiteFooter; fonts?: Pick<SiteFonts, 'package' | 'headingFileId' | 'bodyFileId'> }) {
  await api.put(`/sites/${id}/look`, body)
}

export async function updateSiteRegional(id: string, body: { regional: SiteRegional; languages: SiteLanguages }) {
  await api.put(`/sites/${id}/regional`, body)
}

export async function getSiteNavigation(id: string, area: NavigationArea): Promise<NavigationNode[]> {
  const { data } = await api.get<NavigationNode[]>(`/sites/${id}/navigation`, { params: { area } })
  return data
}

/** SP-284: the site's links from a term set, or (null) those edited in the site. */
export async function setNavigationSource(id: string, termSetId: string | null): Promise<void> {
  await api.put(`/sites/${id}/navigation-source`, { termSetId })
}

export async function saveSiteNavigation(id: string, area: NavigationArea, nodes: NavigationNodeInput[]): Promise<number> {
  const { data } = await api.put<number>(`/sites/${id}/navigation`, { area, nodes })
  return data
}

export async function followSite(id: string, follow: boolean) {
  if (follow) await api.post(`/sites/${id}/follow`)
  else await api.delete(`/sites/${id}/follow`)
}

export async function getSiteContents(id: string): Promise<SiteContents> {
  const { data } = await api.get<SiteContents>(`/sites/${id}/contents`)
  return data
}

export async function applySiteTemplate(id: string, templateId: string): Promise<TemplateRun> {
  const { data } = await api.post<TemplateRun>(`/sites/${id}/template`, { templateId })
  return data
}

export async function listTemplateRuns(id: string): Promise<TemplateRun[]> {
  const { data } = await api.get<TemplateRun[]>(`/sites/${id}/template-runs`)
  return data
}

export async function changeSiteAddress(id: string, alias: string): Promise<string> {
  const { data } = await api.post<string>(`/sites/${id}/address`, { alias })
  return data
}

export async function setSiteLock(id: string, state: SiteLockState) {
  await api.post(`/sites/${id}/lock`, { state })
}

export async function deleteSite(id: string) {
  await api.delete(`/sites/${id}`)
}

export async function restoreSite(id: string) {
  await api.post(`/sites/${id}/restore`)
}

/** Deletes a deleted site for good (BlueSite administrators), without waiting out its 93 days in the trash. */
export async function purgeSite(id: string) {
  await api.delete(`/sites/${id}/purge`)
}

export async function listSiteTemplates(type?: SiteType): Promise<SiteTemplate[]> {
  const { data } = await api.get<SiteTemplate[]>('/sites/templates', { params: cleanParams({ type }) })
  return data
}

export async function listThemes(includeHidden = false): Promise<SiteTheme[]> {
  const { data } = await api.get<SiteTheme[]>('/sites/themes', { params: { includeHidden } })
  return data
}

export async function saveTheme(id: string | null, body: { name: string; palette: ThemePalette; isDark: boolean; hidden: boolean }): Promise<string> {
  const { data } = id ? await api.put<string>(`/sites/themes/${id}`, body) : await api.post<string>('/sites/themes', body)
  return data
}

export async function deleteTheme(id: string) {
  await api.delete(`/sites/themes/${id}`)
}

export async function listSiteRequests(pending: boolean): Promise<SiteRequest[]> {
  const { data } = await api.get<SiteRequest[]>('/sites/requests', { params: { pending } })
  return data
}

export async function decideSiteRequest(id: string, approve: boolean, note?: string): Promise<CreateSiteResult> {
  const { data } = await api.post<CreateSiteResult>(`/sites/requests/${id}/decision`, { approve, note })
  return data
}

export async function cancelSiteRequest(id: string) {
  await api.delete(`/sites/requests/${id}`)
}

/** Query keys of BlueSite (prefix "sites"). */
export const siteKeys = {
  all: ['sites'] as const,
  entitlements: ['sites', 'entitlements'] as const,
  list: (kind: string, query?: string) => ['sites', 'list', kind, query ?? ''] as const,
  byAlias: (alias: string) => ['sites', 'alias', alias] as const,
  contents: (id: string) => ['sites', 'contents', id] as const,
  navigation: (id: string, area: string) => ['sites', 'navigation', id, area] as const,
  templates: (type?: string) => ['sites', 'templates', type ?? ''] as const,
  templateRuns: (id: string) => ['sites', 'template-runs', id] as const,
  themes: (all: boolean) => ['sites', 'themes', all] as const,
  requests: (pending: boolean) => ['sites', 'requests', pending] as const,
}

export interface HubCard {
  id: string
  alias: string
  title: string
  parentHubId?: string | null
  siteCount: number
  canAssociate: boolean
  /** A site joins once a hub owner approves (SP-047). */
  requiresApproval: boolean
}

export interface HubJoinRequest {
  id: string
  siteId: string
  siteTitle: string
  siteAlias: string
  hubId: string
  hubTitle: string
  requesterName: string
  createdAt: string
}

export interface GlobalNavigation {
  homeSiteId?: string | null
  homeSiteAlias?: string | null
  homeSiteTitle?: string | null
  nodes: NavigationNode[]
}

export const listHubs = async () => (await api.get<HubCard[]>('/hubs')).data
export const registerHub = async (siteId: string, on: boolean) => {
  await api.put(`/sites/${siteId}/hub-registration`, { on })
}
/** True when the hub wants an approval: the site joins once a hub owner says yes. */
export const associateHub = async (siteId: string, hubId: string | null) => (await api.put<{ pending: boolean } | ''>(`/sites/${siteId}/hub`, { hubId })).status === 202
export const siteHubRequests = async (siteId: string) => (await api.get<HubJoinRequest[]>(`/sites/${siteId}/hub-requests`)).data
export const cancelHubRequest = async (siteId: string) => {
  await api.delete(`/sites/${siteId}/hub-requests`)
}
export const setHubApproval = async (hubId: string, on: boolean) => {
  await api.put(`/hubs/${hubId}/approval`, { on })
}
export const hubJoinRequests = async (hubId: string) => (await api.get<HubJoinRequest[]>(`/hubs/${hubId}/join-requests`)).data
export const decideHubJoin = async (hubId: string, requestId: string, approve: boolean, note?: string) => {
  await api.post(`/hubs/${hubId}/join-requests/${requestId}/decision`, { approve, note })
}
export const hubPermissions = async (hubId: string) => (await api.get<string[]>(`/hubs/${hubId}/permissions`)).data
export const setHubPermissions = async (hubId: string, principalIds: string[]) => {
  await api.put(`/hubs/${hubId}/permissions`, { principalIds })
}
export interface HubVisitors {
  on: boolean
  accepted: boolean
  visitors: { id: string; kind: string; name: string }[]
}
/** SP-049: the visitors a hub shares with its sites, seen from the hub or from a joined site. */
export const hubVisitors = async (siteId: string) => (await api.get<HubVisitors>(`/sites/${siteId}/hub-visitors`)).data
export const setHubVisitors = async (hubId: string, on: boolean, principalIds: string[]) => {
  await api.put(`/hubs/${hubId}/visitors`, { on, principalIds })
}
export const acceptHubVisitors = async (siteId: string, on: boolean) => {
  await api.put(`/sites/${siteId}/hub-visitors`, { on })
}
export const setHomeSite = async (siteId: string, on: boolean) => {
  await api.put(`/sites/${siteId}/home-site`, { on })
}
export const getGlobalNavigation = async (edit = false) => (await api.get<GlobalNavigation>('/global-navigation', { params: { edit } })).data
export const saveGlobalNavigation = async (nodes: NavigationNodeInput[]) => (await api.put<{ links: number }>('/global-navigation', { nodes })).data.links

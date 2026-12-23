import { api } from './client'
import { downloadFile } from './http'
import type { SiteLockState, SiteType } from './sites'

export type ExternalSharing = 'off' | 'existing_guests' | 'new_and_existing_guests' | 'anyone'
export type AdminSiteStatus = 'active' | 'locked' | 'restricted' | 'deleted' | 'ownerless' | 'inactive' | 'all'

export interface AdminSiteRow {
  id: string
  title: string
  alias: string
  type: SiteType
  hubId?: string | null
  hubTitle?: string | null
  isHub: boolean
  isHomeSite: boolean
  usedBytes: number
  quotaBytes: number
  lastActivityAt: string
  owners: string[]
  suggestedOwner?: string | null
  labelName?: string | null
  externalSharing: ExternalSharing
  lockState: SiteLockState
  createdAt: string
  deletedAt?: string | null
  spaceId: string
  /** SP-310: only members of these groups enter (none = whoever has permission). */
  accessGroups: { id: string; name: string }[]
  restrictDiscovery: boolean
  /** SP-296: devices that are not the organisation's. */
  unmanagedDevices: UnmanagedDeviceAccess
}

export type UnmanagedDeviceAccess = 'full' | 'web_only' | 'blocked'

export interface AdminSitesFilter {
  query?: string
  type?: SiteType
  hubId?: string
  status?: AdminSiteStatus
  sort?: 'title' | 'storage' | 'activity' | 'created'
  page?: number
  pageSize?: number
}

export interface GovernanceRow {
  siteId: string
  siteTitle: string
  siteAlias: string
  itemName?: string | null
  itemId?: string | null
  detail?: string | null
  count: number
  date?: string | null
}

export type GovernanceKind = 'external' | 'anyone_links' | 'unique_permissions' | 'labels'

export interface SiteAccessEntry {
  principalId: string
  kind: string
  name: string
  isGuest: boolean
  level: string
  expiresAt?: string | null
  source: string
}

export interface SiteAccessList {
  siteId: string
  siteTitle: string
  entries: SiteAccessEntry[]
  itemsWithUniquePermissions: number
  openAnyoneLinks: number
  guestCount: number
}

export type AccessReviewStatus = 'pending' | 'confirmed' | 'expired'

export interface AccessReview {
  id: string
  siteId: string
  siteTitle: string
  siteAlias: string
  status: AccessReviewStatus
  createdAt: string
  dueAt: string
  requestedBy?: string | null
  decidedBy?: string | null
  decidedAt?: string | null
  note?: string | null
  entries: number
}

export type OrgAssetKind = 'images' | 'templates' | 'fonts'

export interface OrgAssetLibrary {
  id: string
  siteId: string
  siteTitle: string
  siteAlias: string
  libraryId: string
  libraryName: string
  kind: OrgAssetKind
  name: string
}

export interface OrgAsset {
  id: string
  name: string
  extension: string
  mediaType: string
  libraryId: string
  thumbnailUrl?: string | null
  modifiedAt: string
}

export const adminSites = (f: AdminSitesFilter) =>
  api.get<{ items: AdminSiteRow[]; total: number; page: number; pageSize: number }>('/sites/admin/sites', { params: f }).then((r) => r.data)
export const exportAdminSites = (f: AdminSitesFilter, format: 'xlsx' | 'pdf') => downloadFile('/sites/admin/sites/export', { ...f, format }, `sites.${format}`)
export const setSiteOwners = (siteId: string, primaryOwnerId: string, ownerIds: string[]) => api.put(`/sites/admin/sites/${siteId}/owners`, { primaryOwnerId, ownerIds })
export const setSiteQuota = (siteId: string, quotaGb: number) => api.put(`/sites/admin/sites/${siteId}/quota`, { quotaGb })
export const setSiteSharing = (siteId: string, external: ExternalSharing | null) => api.put(`/sites/admin/sites/${siteId}/sharing`, { external })
/** SP-310: only members of these groups enter; the content may stay out of organisation-wide search. */
export const setSiteDevices = (siteId: string, access: UnmanagedDeviceAccess) => api.put(`/sites/admin/sites/${siteId}/unmanaged-devices`, { access })

export const setSiteRestriction = (siteId: string, groupIds: string[], restrictDiscovery: boolean) =>
  api.put(`/sites/admin/sites/${siteId}/restriction`, { groupIds, restrictDiscovery })
export const governanceReport = (kind: GovernanceKind) => api.get<GovernanceRow[]>(`/sites/admin/reports/${kind}`).then((r) => r.data)
export const startAccessReviews = (siteIds: string[], dueDays: number) =>
  api.post<{ started: number }>('/sites/admin/access-reviews', { siteIds, dueDays }).then((r) => r.data)
export const adminAccessReviews = () => api.get<AccessReview[]>('/sites/admin/access-reviews').then((r) => r.data)
export const siteAccessList = (siteId: string) => api.get<SiteAccessList>(`/sites/${siteId}/access`).then((r) => r.data)
export const siteAccessReviews = (siteId: string) => api.get<AccessReview[]>(`/sites/${siteId}/access-reviews`).then((r) => r.data)
export const confirmAccessReview = (id: string, note?: string) => api.post(`/sites/access-reviews/${id}/confirm`, { note })
export const orgAssetLibraries = () => api.get<OrgAssetLibrary[]>('/sites/admin/asset-libraries').then((r) => r.data)
export const addOrgAssetLibrary = (body: { siteId: string; libraryId: string; kind: OrgAssetKind; name?: string }) => api.post('/sites/admin/asset-libraries', body)
export const removeOrgAssetLibrary = (id: string) => api.delete(`/sites/admin/asset-libraries/${id}`)
export const orgAssets = (kind: OrgAssetKind, query?: string) => api.get<OrgAsset[]>('/org-assets', { params: { kind, query } }).then((r) => r.data)

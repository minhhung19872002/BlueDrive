import { api } from './client'

/** Sharing on the new permission model (items/{id}/permissions, inheritance, general access, access requests). */

export type PrincipalKind = 'user' | 'group' | 'org_unit' | 'org_unit_tree' | 'space_group' | 'everyone' | 'guest' | 'link' | 'role'

export interface PermissionLevel {
  id: string
  code: string
  name: string
  description: string
  rights: number
  isSystem: boolean
  sortOrder: number
  rightNames?: string[]
  isCustomized?: boolean
}

export interface AccessRightInfo {
  name: string
  group: string
  description: string
}

export async function listAccessRights(): Promise<AccessRightInfo[]> {
  const { data } = await api.get<AccessRightInfo[]>('/admin/permission-levels/rights')
  return data
}

export async function savePermissionLevel(id: string | null, body: { name: string; description: string; rights: string[] }): Promise<void> {
  if (id) await api.put(`/admin/permission-levels/${id}`, body)
  else await api.post('/admin/permission-levels', body)
}

export async function deletePermissionLevel(id: string): Promise<void> {
  await api.delete(`/admin/permission-levels/${id}`)
}

export async function resetPermissionLevel(id: string): Promise<void> {
  await api.post(`/admin/permission-levels/${id}/reset`)
}

export interface ItemPermission {
  id: string
  principalKind: PrincipalKind
  principalId: string
  principalName: string
  detail: string | null
  levelId: string
  levelName: string
  expiresAt: string | null
  origin: 'direct' | 'inherited' | 'space'
  originLabel: string
  editable: boolean
  appliesToChildren: boolean
}

export interface ItemPermissions {
  itemId: string
  name: string
  kind: 'space' | 'drive' | 'library' | 'folder' | 'file' | 'shortcut'
  hasUniqueAcl: boolean
  inheritsFrom: string | null
  inheritsFromId: string | null
  canManage: boolean
  canShare: boolean
  generalAccess: 'restricted' | 'organization'
  generalAccessLevelId: string | null
  /** The item's library approves content: "Duyệt nội dung" is offered only then. */
  approvalEnabled: boolean
  ownerId: string | null
  ownerName: string | null
  entries: ItemPermission[]
}

export interface PrincipalTarget {
  kind: PrincipalKind
  id: string
}

export interface GrantRequest {
  targets: PrincipalTarget[]
  /** People by email: internal users, or guests from outside (invited if new). */
  emails?: string[]
  levelId: string
  expiresAt: string | null
  notify: boolean
  message: string | null
}

export interface AccessInfo {
  itemId: string
  hasAccess: boolean
  ownerName: string | null
  requestPending: boolean
}

export interface AccessRequest {
  id: string
  itemId: string
  itemName: string
  itemKind: string
  requesterId: string
  requesterName: string
  requestedLevelId: string
  requestedLevelName: string
  message: string | null
  status: 'pending' | 'approved' | 'rejected' | 'expired'
  createdAt: string
  decidedBy: string | null
  decidedLevelId: string | null
  decidedAt: string | null
}

export async function listPermissionLevels(): Promise<PermissionLevel[]> {
  const { data } = await api.get<PermissionLevel[]>('/permission-levels')
  return data
}

export async function getItemPermissions(itemId: string): Promise<ItemPermissions> {
  const { data } = await api.get<ItemPermissions>(`/items/${itemId}/permissions`)
  return data
}

export async function grantItemPermission(itemId: string, body: GrantRequest): Promise<{ granted: number }> {
  const { data } = await api.post<{ granted: number }>(`/items/${itemId}/permissions`, body)
  return data
}

export async function updateItemPermission(itemId: string, entryId: string, body: { levelId?: string; expiresAt?: string | null; clearExpiry?: boolean }): Promise<void> {
  await api.patch(`/items/${itemId}/permissions/${entryId}`, body)
}

export async function revokeItemPermission(itemId: string, entryId: string): Promise<void> {
  await api.delete(`/items/${itemId}/permissions/${entryId}`)
}

export async function breakInheritance(itemId: string, copy: boolean): Promise<void> {
  await api.post(`/items/${itemId}/inheritance`, null, { params: { copy } })
}

export async function restoreInheritance(itemId: string, recursive: boolean): Promise<void> {
  await api.delete(`/items/${itemId}/inheritance`, { params: { recursive } })
}

export async function setGeneralAccess(itemId: string, mode: 'restricted' | 'organization', levelId: string | null): Promise<void> {
  await api.put(`/items/${itemId}/general-access`, { mode, levelId })
}

export async function getAccessInfo(itemId: string): Promise<AccessInfo> {
  const { data } = await api.get<AccessInfo>(`/items/${itemId}/access-info`)
  return data
}

export async function requestAccess(itemId: string, levelId: string, message: string | null): Promise<void> {
  await api.post(`/items/${itemId}/access-requests`, { levelId, message })
}

export async function listAccessRequests(mine = false): Promise<AccessRequest[]> {
  const { data } = await api.get<AccessRequest[]>('/access-requests', { params: { mine } })
  return data
}

export async function decideAccessRequest(id: string, approve: boolean, levelId: string | null, note: string | null): Promise<void> {
  await api.post(`/access-requests/${id}/decide`, { approve, levelId, note })
}

/** Spec 5.4, strictest first. */
export const EXTERNAL_LEVELS = ['off', 'existing_guests', 'new_and_existing_guests', 'anyone'] as const
export type ExternalSharing = (typeof EXTERNAL_LEVELS)[number]

export interface ItemSharingPolicy {
  external: ExternalSharing
  externalLabel: string
  externalSource: string
  anyoneLinkMaxDays: number
  anyoneLinksAllowed: boolean
  membersShareOutside: boolean
  allowItemSharing: boolean
  inSpace: boolean
  itemExternal: ExternalSharing | null
  canChangeItem: boolean
  /** False when the administrator lets only some groups share outside the organisation and the person is in none of them. */
  canShareOutside: boolean
  /** The organisation's default link, narrowed to what this person may make here (made when the link tab opens). */
  defaultLinkScope: 'existing' | 'organization' | 'anyone'
  defaultLinkLevel: 'view' | 'edit'
}

export interface SpaceSharingPolicy {
  workspaceId: string
  external: ExternalSharing | null
  systemExternal: ExternalSharing
  membersShareOutside: boolean
  allowItemSharing: boolean
  accessRequestDeciders: 'item_managers' | 'space_owners'
  canEdit: boolean
}

export async function getItemSharingPolicy(itemId: string): Promise<ItemSharingPolicy> {
  const { data } = await api.get<ItemSharingPolicy>(`/items/${itemId}/sharing-policy`)
  return data
}

export async function setItemExternalSharing(itemId: string, external: ExternalSharing | null): Promise<void> {
  await api.put(`/items/${itemId}/external-sharing`, { external })
}

export async function getSpaceSharingPolicy(workspaceId: string): Promise<SpaceSharingPolicy> {
  const { data } = await api.get<SpaceSharingPolicy>(`/workspaces/${workspaceId}/sharing-policy`)
  return data
}

export async function setSpaceSharingPolicy(
  workspaceId: string,
  body: Pick<SpaceSharingPolicy, 'external' | 'membersShareOutside' | 'allowItemSharing' | 'accessRequestDeciders'>,
): Promise<void> {
  await api.put(`/workspaces/${workspaceId}/sharing-policy`, body)
}

export interface RenewalInfo {
  kind: 'permission' | 'link'
  id: string
  itemId: string
  itemName: string
  itemKind: string
  who: string
  levelName: string | null
  expiresAt: string | null
  expired: boolean
  canExtend: boolean
  canRequest: boolean
  maxDays: number | null
}

export async function getRenewal(kind: 'permission' | 'link', id: string): Promise<RenewalInfo> {
  const { data } = await api.get<RenewalInfo>(`/renewals/${kind}/${id}`)
  return data
}

export async function extendRenewal(kind: 'permission' | 'link', id: string, days: number): Promise<RenewalInfo> {
  const { data } = await api.post<RenewalInfo>(`/renewals/${kind}/${id}/extend`, { days })
  return data
}

export async function requestRenewal(entryId: string): Promise<void> {
  await api.post(`/renewals/permission/${entryId}/request`)
}

/** A guest of the organisation (BlueID guest account, step B9b-2). */
export interface Guest {
  id: string
  email: string
  name: string
  lastLoginAt: string | null
  isActive: boolean
  sharedItems: number
}

export async function listGuests(query: string): Promise<Guest[]> {
  const { data } = await api.get<Guest[]>('/admin/guests', { params: { query: query || undefined } })
  return data
}

/** One way a person gets access ("Check permissions", SP-038). */
export interface PermissionSourceDto {
  kind: string
  principal: string
  principalKind: PrincipalKind
  level: string
  rights: string
  scope: string
  origin: 'direct' | 'space_default' | 'link' | 'inherited' | 'emergency'
  expiresAt: string | null
}

export interface PermissionExplanation {
  effective: string
  scopeName: string
  inherited: boolean
  sources: PermissionSourceDto[]
  restrictions: string[]
}

export async function explainPermissions(itemId: string, userId: string): Promise<PermissionExplanation> {
  const { data } = await api.get<PermissionExplanation>(`/items/${itemId}/explain`, { params: { user: userId } })
  return data
}

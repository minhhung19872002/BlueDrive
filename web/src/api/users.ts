import { api } from './client'
import { cleanParams, downloadFile } from './http'
import type {
  UserDto,
  UserFilter,
  UserGroupDto,
  UserLookupDto,
} from '@/types/admin'
import type { ExportFormat, Paged, PageParams } from '@/types/common'

// ---------- Users ----------
export async function listUsers(params: UserFilter & PageParams): Promise<Paged<UserDto>> {
  const { data } = await api.get<Paged<UserDto>>('/users', { params: cleanParams(params) })
  return data
}

export async function lookupUsers(q: string, take = 20): Promise<UserLookupDto[]> {
  const { data } = await api.get<UserLookupDto[]>('/users/lookup', { params: cleanParams({ q, take }) })
  return data
}

export function exportUsers(filter: UserFilter, format: ExportFormat): Promise<void> {
  return downloadFile('/users/export', { ...filter, format }, `nguoi-dung.${format}`)
}

// ---------- User groups ----------
export async function listUserGroups(params: PageParams): Promise<Paged<UserGroupDto>> {
  const { data } = await api.get<Paged<UserGroupDto>>('/user-groups', { params: cleanParams(params) })
  return data
}

/** BlueDrive roles of a group: every member, nested groups included, has them (BlueID mode, step B3). */
export async function getUserGroupRoles(id: string): Promise<string[]> {
  const { data } = await api.get<string[]>(`/user-groups/${id}/roles`)
  return data
}

export async function setUserGroupRoles(id: string, roleIds: string[]): Promise<void> {
  await api.put(`/user-groups/${id}/roles`, { roleIds })
}

/** BlueDrive roles of a person; in BlueID mode the rest of the person is managed in BlueID. */
export async function setUserRoles(id: string, roleIds: string[]): Promise<void> {
  await api.put(`/users/${id}/roles`, { roleIds })
}

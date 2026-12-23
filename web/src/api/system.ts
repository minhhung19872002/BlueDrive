import { api } from './client'
import { cleanParams } from './http'
import type { NotificationDto, PlatformInfo, SettingDto, SettingValue, TenantRow } from '@/types/admin'
import type { Paged, PageParams } from '@/types/common'

// ---------- Settings ----------
export async function listSettings(): Promise<SettingDto[]> {
  const { data } = await api.get<SettingDto[]>('/settings')
  return data
}

/** Whether the signed-in administrator operates the platform (step B8e). */
export async function getPlatformInfo(): Promise<PlatformInfo> {
  const { data } = await api.get<PlatformInfo>('/platform')
  return data
}

/** The organisations (tenants) of the platform: platform operators only. */
export async function listTenants(): Promise<TenantRow[]> {
  const { data } = await api.get<TenantRow[]>('/platform/tenants')
  return data
}

export async function updateSettings(values: Record<string, SettingValue>): Promise<{ changed: number }> {
  const { data } = await api.put<{ changed: number }>('/settings', values)
  return data
}

// ---------- Notifications ----------
export async function listNotifications(params: PageParams & { unreadOnly?: boolean }): Promise<Paged<NotificationDto>> {
  const { data } = await api.get<Paged<NotificationDto>>('/notifications', { params: cleanParams(params) })
  return data
}

export async function getUnreadNotificationCount(): Promise<number> {
  const { data } = await api.get<{ count: number }>('/notifications/unread-count')
  return data.count
}

/** Mark the given notifications as read; an empty list marks all as read. */
export async function markNotificationsRead(ids: string[] = []): Promise<{ updated: number }> {
  const { data } = await api.post<{ updated: number }>('/notifications/mark-read', ids)
  return data
}


/** A custom app tile the organization's administrator set in BlueAdmin. */
export interface LauncherTile {
  id: string
  name: string
  url: string
  description: string | null
  iconUrl: string | null
}

/** The organization's app tiles; empty when there are none, for guests, or when BlueAdmin cannot be reached. */
export async function getLauncherTiles(): Promise<LauncherTile[]> {
  const { data } = await api.get<{ items: LauncherTile[] }>('/launcher/tiles')
  return data.items
}

/** A short message of the organization, written in BlueAdmin. Plain text. */
export interface OrgMessage {
  id: string
  title: string
  body: string | null
  buttonText: string | null
  buttonUrl: string | null
  urgent: boolean
  endAt: string | null
}

/** The messages for the person signed in; empty when there are none, for guests, or when BlueAdmin cannot be reached. */
export async function getOrgMessages(): Promise<OrgMessage[]> {
  const { data } = await api.get<{ items: OrgMessage[] }>('/launcher/messages')
  return data.items
}

/** Told to BlueAdmin, which only counts people; a report that fails is dropped. */
export function reportOrgMessage(id: string, event: 'SHOWN' | 'CLICKED' | 'DISMISSED'): void {
  void api.post(`/launcher/messages/${encodeURIComponent(id)}/events`, { event }).catch(() => undefined)
}

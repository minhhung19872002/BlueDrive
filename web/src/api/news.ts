import type { UserLookupDto } from '@/types/admin'
import { api } from './client'
import { downloadFile } from './http'
import type { ListFilter, ListGroup } from './lists'

export interface NewsItem {
  pageId: string
  siteId: string
  siteAlias: string
  siteTitle: string
  title: string
  description?: string | null
  thumbnailFileId?: string | null
  authorName?: string | null
  publishedAt?: string | null
  isLink: boolean
  linkUrl?: string | null
  boosted: boolean
  orgNews: boolean
  topicHeader?: string | null
  likes: number
  comments: number
}

export interface HighlightedItem {
  kind: 'page' | 'news' | 'file' | 'video' | 'listItem'
  id: string
  title: string
  description?: string | null
  siteId: string
  siteAlias: string
  url: string
  modifiedAt: string
  authorName?: string | null
  thumbnailFileId?: string | null
  extension?: string | null
  /** Sorted by "most viewed": views of the last 30 days. */
  views?: number | null
  /** Sorted by "trending": this week's views minus the week before's. */
  trend?: number | null
}

export interface EventItem {
  id: string
  listId: string
  title: string
  start?: string | null
  end?: string | null
  allDay: boolean
  location?: string | null
  category?: string | null
  onlineLink?: string | null
  registrations: number
  registered: boolean
  /** Hub events: the site the event belongs to. */
  siteAlias?: string | null
}

export interface PersonCard {
  id: string
  name: string
  position?: string | null
  unit?: string | null
  email?: string | null
  phone?: string | null
  managerId?: string | null
  avatarFileId?: string | null
}

export interface SiteActivity {
  action: string
  kind: string
  resourceId: string
  name?: string | null
  who?: string | null
  at: string
  url?: string | null
}

export const newsKeys = { all: ['news'] as const }

export async function getNews(p: {
  source: string; siteIds?: string[]; authorId?: string; search?: string; take?: number; skip?: number; pinnedIds?: string[]
  withinDays?: number; properties?: { key: string; value: string }[]
}) {
  const params = new URLSearchParams({ source: p.source, take: String(p.take ?? 10), skip: String(p.skip ?? 0) })
  ;(p.siteIds ?? []).forEach((id) => params.append('siteIds', id))
  ;(p.pinnedIds ?? []).forEach((id) => params.append('pinnedIds', id))
  if (p.authorId) params.set('authorId', p.authorId)
  if (p.search) params.set('search', p.search)
  if (p.withinDays) params.set('withinDays', String(p.withinDays))
  for (const { key, value } of p.properties ?? []) {
    params.append('propertyKey', key)
    params.append('propertyValue', value)
  }
  return (await api.get<NewsItem[]>(`/news?${params.toString()}`)).data
}
export const boostNews = async (pageId: string, order: number | null, until: string | null) => {
  await api.put(`/pages/${pageId}/boost`, { order, until })
}
export const setOrgNewsSite = async (siteId: string, on: boolean) => {
  await api.put(`/sites/${siteId}/org-news`, { on })
}
export const previewLink = async (url: string) => (await api.post<{ url: string; title?: string | null; description?: string | null; siteName?: string | null }>('/link-preview', { url })).data
export const createNewsLink = async (siteId: string, body: { url: string; title: string; description?: string; thumbnailFileId?: string }) =>
  (await api.post<{ id: string }>(`/sites/${siteId}/news-links`, body)).data.id

export interface DigestInput {
  siteId: string
  subject: string
  intro?: string
  pageIds: string[]
  userIds?: string[]
  groupIds?: string[]
}
/** SP-149: the site's automatic digest (daily or weekly at 08:00). */
export interface DigestSchedule {
  enabled: boolean
  frequency: 'daily' | 'weekly'
  dayOfWeek: number
  subject: string
  intro?: string | null
  userIds: string[]
  groupIds: string[]
  lastSentAt?: string | null
  nextRunAt?: string | null
  /** The recipients' names, for the form. */
  users: UserLookupDto[]
}
export type DigestScheduleInput = Omit<DigestSchedule, 'lastSentAt' | 'nextRunAt' | 'users'>
/** Null while the site has none (the API answers 204). */
export const getDigestSchedule = async (siteId: string) => {
  const r = await api.get<DigestSchedule>(`/sites/${siteId}/news-digest-schedule`)
  return r.status === 204 || !r.data ? null : r.data
}
export const saveDigestSchedule = async (siteId: string, input: DigestScheduleInput) =>
  (await api.put<DigestSchedule>(`/sites/${siteId}/news-digest-schedule`, input)).data
export const previewDigest = async (input: DigestInput) => (await api.post<string>('/news-digests/preview', input, { responseType: 'text' })).data
export const sendDigest = async (input: DigestInput) => (await api.post<{ sent: number }>('/news-digests', input)).data.sent

export const highlighted = async (body: { scope: 'site' | 'all'; siteId?: string; kinds: string[]; withinDays?: number; search?: string; sort?: string; take?: number }) =>
  (await api.post<HighlightedItem[]>('/highlighted-content', body)).data
export const listStats = async (listId: string, filters: ListFilter[], groupBy?: string) =>
  (await api.post<{ count: number; groups: ListGroup[] }>(`/lists/${listId}/stats`, { filters, groupBy })).data
export const listEvents = async (listId: string, take: number) => (await api.get<EventItem[]>(`/lists/${listId}/events`, { params: { take } })).data
export const listHubEvents = async (hubId: string, take: number) => (await api.get<EventItem[]>(`/hubs/${hubId}/events`, { params: { take } })).data
export const registerEvent = async (itemId: string, register: boolean) => (await api.put<{ count: number }>(`/list-items/${itemId}/registration`, { register })).data.count
export const downloadIcs = (itemId: string) => downloadFile(`/list-items/${itemId}/ics`, undefined, 'event.ics')
export async function getPeople(ids: string[]) {
  const params = new URLSearchParams()
  ids.forEach((id) => params.append('ids', id))
  return (await api.get<PersonCard[]>(`/people?${params.toString()}`)).data
}
export const orgChart = async (userId: string) => (await api.get<{ managers: PersonCard[]; person: PersonCard; reports: PersonCard[] }>(`/people/${userId}/org-chart`)).data
export const setManager = async (userId: string, managerId: string | null) => {
  await api.put(`/users/${userId}/manager`, { managerId })
}
export const siteActivity = async (siteId: string, take: number) => (await api.get<SiteActivity[]>(`/sites/${siteId}/activity`, { params: { take } })).data

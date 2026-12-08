import { api, API_BASE_URL } from './client'
import { CSRF_HEADER } from './identity'

export type AnalyticsDays = 7 | 30 | 90

export interface UsageTotals {
  views: number
  /** null when the tenant keeps counts only (no viewer names). */
  uniqueViewers: number | null
  averageReadSeconds: number | null
  desktopViews: number
  mobileViews: number
}

export interface UsageDay {
  day: string
  views: number
  uniqueViewers: number | null
}

export interface UsageHour {
  weekday: number
  hour: number
  views: number
}

export interface PopularItem {
  id: string
  title: string
  kind: 'page' | 'news' | 'file'
  url: string
  views: number
  uniqueViewers: number | null
}

export interface SiteAnalytics {
  days: number
  viewersTracked: boolean
  timeZone: string
  totals: UsageTotals
  trend: UsageDay[]
  hours: UsageHour[]
  topPages: PopularItem[]
  topNews: PopularItem[]
  topFiles: PopularItem[]
  /** Only for who manages the site's permissions. */
  sharedExternally?: SharedExternallyItem[] | null
}

export interface SharedExternallyItem {
  id: string
  name: string
  kind: string
  url: string | null
  anyoneLinks: number
  guests: number
}

export interface PageAnalytics {
  days: number
  viewersTracked: boolean
  totals: UsageTotals
  trend: UsageDay[]
}

export const siteAnalytics = (siteId: string, days: AnalyticsDays) => api.get<SiteAnalytics>(`/sites/${siteId}/analytics`, { params: { days } }).then((r) => r.data)
export const pageAnalytics = (pageId: string, days: AnalyticsDays) => api.get<PageAnalytics>(`/pages/${pageId}/analytics`, { params: { days } }).then((r) => r.data)
export const recomputeAnalytics = (days: number) => api.post<{ rows: number }>('/sites/analytics/recompute', null, { params: { days } }).then((r) => r.data)

/** Reports the reading time when the reader leaves; keepalive lets it finish while the tab closes. */
export function sendReadTime(viewId: string, seconds: number) {
  void fetch(`${API_BASE_URL}/page-views/${viewId}/read-time`, {
    method: 'POST',
    keepalive: true,
    headers: { 'Content-Type': 'application/json', [CSRF_HEADER]: '1' },
    body: JSON.stringify({ seconds: Math.round(seconds) }),
  }).catch(() => undefined)
}

import dayjs from 'dayjs'
import type { TFunction } from 'i18next'
import type { DriveItem } from '@/types/drive'

/** OneDrive's "Group by" of the list view (OD-159). */
export const GROUP_BYS = ['none', 'type', 'modified', 'owner'] as const
export type GroupBy = (typeof GROUP_BYS)[number]

export interface ItemGroup {
  key: string
  label: string
  items: DriveItem[]
}

/** Date buckets, newest first, like OneDrive's grouping by Modified. */
const BUCKETS = ['today', 'yesterday', 'thisWeek', 'lastWeek', 'thisMonth', 'lastMonth', 'older', 'unknown'] as const

function bucket(updatedAt: string | null, now: dayjs.Dayjs): (typeof BUCKETS)[number] {
  if (!updatedAt) return 'unknown'
  const at = dayjs(updatedAt)
  const today = now.startOf('day')
  if (!at.isBefore(today)) return 'today'
  if (!at.isBefore(today.subtract(1, 'day'))) return 'yesterday'
  const week = now.startOf('week')
  if (!at.isBefore(week)) return 'thisWeek'
  if (!at.isBefore(week.subtract(1, 'week'))) return 'lastWeek'
  const month = now.startOf('month')
  if (!at.isBefore(month)) return 'thisMonth'
  if (!at.isBefore(month.subtract(1, 'month'))) return 'lastMonth'
  return 'older'
}

/**
 * Splits the listed items into groups; null when not grouping. Folders come first when grouping by type; date groups go newest
 * first; other groups keep the order in which the sorted listing first shows them. Only the loaded page is grouped.
 */
export function groupItems(items: DriveItem[], by: GroupBy, t: TFunction, now = dayjs()): ItemGroup[] | null {
  if (by === 'none') return null
  const groups = new Map<string, ItemGroup>()
  const add = (key: string, label: string, item: DriveItem) => {
    const g = groups.get(key) ?? { key, label, items: [] }
    g.items.push(item)
    groups.set(key, g)
  }
  for (const item of items) {
    if (by === 'type') {
      if (item.type === 'folder') add('folder', t('drive.group.folders'), item)
      else add(item.mediaType ?? 'other', t(`mediaType.${item.mediaType ?? 'other'}`), item)
    } else if (by === 'modified') {
      const b = bucket(item.updatedAt, now)
      add(b, t(`drive.group.${b}`), item)
    } else {
      add(item.createdBy ?? '', item.createdByName ?? t('drive.group.noOwner'), item)
    }
  }
  const list = [...groups.values()]
  if (by === 'modified') list.sort((a, b) => BUCKETS.indexOf(a.key as (typeof BUCKETS)[number]) - BUCKETS.indexOf(b.key as (typeof BUCKETS)[number]))
  if (by === 'type') list.sort((a, b) => Number(b.key === 'folder') - Number(a.key === 'folder'))
  return list
}

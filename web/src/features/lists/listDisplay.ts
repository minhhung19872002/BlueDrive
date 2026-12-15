import type { TFunction } from 'i18next'
import dayjs from 'dayjs'
import localizedFormat from 'dayjs/plugin/localizedFormat'

dayjs.extend(localizedFormat)
import type { ColumnType, FormLayout, ItemsPage, ListColumn, ListItem, ListView, RowFormatRule } from '@/api/lists'

/** The named colours of the declarative formatter (server: ListFormat.Colors) → accessible fills and texts (WCAG AA on white). */
export const COLOR_TOKENS: Record<string, { bg: string; fg: string }> = {
  red: { bg: '#c50f1f', fg: '#ffffff' }, orange: { bg: '#bc4b09', fg: '#ffffff' }, yellow: { bg: '#fde300', fg: '#3d3a00' },
  green: { bg: '#107c10', fg: '#ffffff' }, teal: { bg: '#00727a', fg: '#ffffff' }, blue: { bg: '#0f6cbd', fg: '#ffffff' },
  purple: { bg: '#5c2e91', fg: '#ffffff' }, pink: { bg: '#bf0077', fg: '#ffffff' }, gray: { bg: '#5c5c5c', fg: '#ffffff' },
  'red-soft': { bg: '#fdd8db', fg: '#6e0811' }, 'orange-soft': { bg: '#fde5d1', fg: '#6b2a04' }, 'yellow-soft': { bg: '#fef7b2', fg: '#4d4700' },
  'green-soft': { bg: '#dff6dd', fg: '#0e4a0b' }, 'teal-soft': { bg: '#cfecee', fg: '#00474c' }, 'blue-soft': { bg: '#dbe9f9', fg: '#0a3f70' },
  'purple-soft': { bg: '#e8dff4', fg: '#3b1d5e' }, 'pink-soft': { bg: '#f9d9ec', fg: '#6b0042' }, 'gray-soft': { bg: '#ebebeb', fg: '#333333' },
}

export const COLOR_NAMES = Object.keys(COLOR_TOKENS)

export const SYSTEM_FIELDS = ['id', 'createdAt', 'createdBy', 'updatedAt', 'updatedBy', 'approval'] as const

/** Columns plus the item's own fields, for pickers (views, filters, totals). */
export function fieldOptions(columns: ListColumn[], t: (k: string) => string) {
  return [
    ...columns.map((c) => ({ value: c.key, label: c.name })),
    ...SYSTEM_FIELDS.map((k) => ({ value: k, label: t(`lists.system.${k}`) })),
  ]
}

export function fieldName(key: string, columns: ListColumn[], t: (k: string) => string) {
  return columns.find((c) => c.key === key)?.name ?? t(`lists.system.${key}`)
}

/** The value of a field of an item (values and the item's own fields). */
export function rawValue(item: ListItem, key: string): unknown {
  switch (key) {
    case 'id':
      return item.number
    case 'createdAt':
      return item.createdAt
    case 'updatedAt':
      return item.modifiedAt ?? item.createdAt
    case 'createdBy':
      return item.createdBy?.id ?? null
    case 'updatedBy':
      return item.modifiedBy?.id ?? null
    case 'approval':
      return item.approvalStatus
    default:
      return item.values[key] ?? null
  }
}

const isDateOnly = (d: dayjs.Dayjs) => d.hour() === 0 && d.minute() === 0

/** A value as text: names of people, titles of lookups, local dates, currencies. */
export function displayValue(column: ListColumn | undefined, key: string, item: ListItem, page: Pick<ItemsPage, 'people' | 'lookups'> & { terms?: Record<string, string> | null }, t: TFunction): string {
  if (key === 'createdBy') return item.createdBy?.name ?? ''
  if (key === 'updatedBy') return item.modifiedBy?.name ?? item.createdBy?.name ?? ''
  if (key === 'createdAt' || key === 'updatedAt') return dayjs(rawValue(item, key) as string).format('L LT')
  if (key === 'approval') return t(`lists.approval.${item.approvalStatus}`)
  const v = rawValue(item, key)
  if (v === null || v === undefined || v === '') return ''
  if (!column) return String(v)
  const one = (x: unknown): string => {
    if (x === null || x === undefined) return ''
    const type = column.type === 'calculated' ? column.resultType ?? 'text' : column.type
    if (typeof x === 'string' && /^#[A-Z/0!?]+$/.test(x)) return x // formula error code
    switch (type) {
      case 'person':
        return page.people[String(x)] ?? ''
      case 'catalog':
      case 'term':
        return page.terms?.[String(x)] ?? ''
      case 'lookup': {
        const target = page.lookups[String(x)]
        return target ? String(target[column.lookupColumn ?? 'title'] ?? '') : ''
      }
      case 'date_time': {
        const d = dayjs(String(x))
        return d.isValid() ? d.format(isDateOnly(d) ? 'L' : 'L LT') : String(x)
      }
      case 'boolean':
        return x === true ? t('lists.yes') : t('lists.no')
      case 'currency':
        return typeof x === 'number' ? new Intl.NumberFormat(undefined, { style: 'currency', currency: column.currency ?? 'VND' }).format(x) : String(x)
      case 'number':
        return typeof x === 'number' ? new Intl.NumberFormat().format(x) : String(x)
      case 'rating':
        return '★'.repeat(Number(x)) + '☆'.repeat(Math.max(0, 5 - Number(x)))
      default:
        return String(x)
    }
  }
  return Array.isArray(v) ? v.map(one).filter(Boolean).join('; ') : one(v)
}

/** Lookup extra columns shown next to a lookup ("Customer: City"). */
export function lookupExtras(column: ListColumn, item: ListItem, page: Pick<ItemsPage, 'lookups'>): { key: string; value: string }[] {
  const id = item.values[column.key]
  if (typeof id !== 'string' || column.lookupExtra.length === 0) return []
  const target = page.lookups[id]
  return target ? column.lookupExtra.map((k) => ({ key: k, value: String(target[k] ?? '') })) : []
}

function compare(a: unknown, b: unknown): number {
  if (typeof a === 'number' && typeof b === 'number') return a - b
  return String(a ?? '').localeCompare(String(b ?? ''), undefined, { sensitivity: 'base', numeric: true })
}

/** The first matching rule of the view's row formatting (same operators as filters; "overdue" = a date before today). */
export function rowColor(view: ListView | undefined, item: ListItem): string | undefined {
  const rules: RowFormatRule[] = view?.format?.rows ?? []
  for (const r of rules) {
    const v = rawValue(item, r.column)
    const empty = v === null || v === undefined || v === '' || (Array.isArray(v) && v.length === 0)
    let hit = false
    switch (r.op) {
      case 'empty': hit = empty; break
      case 'notempty': hit = !empty; break
      case 'eq': hit = Array.isArray(v) ? v.includes(r.value) : compare(v, r.value) === 0; break
      case 'ne': hit = compare(v, r.value) !== 0; break
      case 'gt': hit = !empty && compare(v, r.value) > 0; break
      case 'ge': hit = !empty && compare(v, r.value) >= 0; break
      case 'lt': hit = !empty && compare(v, r.value) < 0; break
      case 'le': hit = !empty && compare(v, r.value) <= 0; break
      case 'contains': hit = String(v ?? '').toLowerCase().includes(String(r.value ?? '').toLowerCase()); break
      case 'overdue': hit = !empty && dayjs(String(v)).isBefore(dayjs().startOf('day')); break
      default: break
    }
    if (hit) return r.color
  }
  return undefined
}

/** A location column's value on the map (SP-202): "lat, lon" as a point, anything else as a search. */
export function mapUrl(place: string): string {
  const m = /^\s*(-?\d{1,2}(?:\.\d+)?)\s*,\s*(-?\d{1,3}(?:\.\d+)?)\s*$/.exec(place)
  if (m && Math.abs(Number(m[1])) <= 90 && Math.abs(Number(m[2])) <= 180) return `https://www.openstreetmap.org/?mlat=${m[1]}&mlon=${m[2]}#map=16/${m[1]}/${m[2]}`
  return `https://www.openstreetmap.org/search?query=${encodeURIComponent(place)}`
}

export function itemTitle(item: ListItem): string {
  const v = item.values.title
  return typeof v === 'string' && v ? v : `#${item.number}`
}

/** Copy text cells (tab separated, like Excel) — the grid's copy / paste. */
export function parseClipboard(text: string): string[][] {
  return text.replace(/\r\n/g, '\n').replace(/\n$/, '').split('\n').map((line) => line.split('\t'))
}

/** Sections of the form layout; columns not placed go to the last section (like SharePoint), hidden columns are left out. */
export function formSections(layout: FormLayout | null | undefined, columns: ListColumn[], untitled: string) {
  const visible = columns.filter((c) => !c.hidden)
  const placed = new Set<string>()
  const sections = (layout?.sections ?? []).map((s) => {
    const cols = s.columns.map((k) => visible.find((c) => c.key === k)).filter((c): c is ListColumn => !!c)
    cols.forEach((c) => placed.add(c.key))
    return { title: s.title, columns: cols }
  })
  const rest = visible.filter((c) => !placed.has(c.key))
  if (rest.length > 0) {
    if (sections.length === 0) sections.push({ title: untitled, columns: [] })
    sections[sections.length - 1].columns.push(...rest)
  }
  return sections
}

export const COLUMN_TYPES: ColumnType[] = [
  'text', 'multiline_text', 'number', 'currency', 'date_time', 'boolean', 'choice', 'multi_choice', 'person', 'lookup', 'link', 'location', 'image',
  'calculated', 'rating', 'tags', 'catalog', 'term',
]

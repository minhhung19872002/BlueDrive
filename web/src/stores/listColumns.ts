import { create } from 'zustand'
import { GROUP_BYS, type GroupBy } from '@/features/drive/explorer/grouping'

/** Columns of the explorer list a person may show or hide (OD-158); the name is always shown. */
export const LIST_COLUMNS = ['owner', 'updatedAt', 'createdAt', 'size', 'type', 'tags'] as const
export type ListColumn = (typeof LIST_COLUMNS)[number]

const KEY = 'bd.listColumns'
const GROUP_KEY = 'bd.listGroupBy'
const DEFAULT: ListColumn[] = ['owner', 'updatedAt', 'size']

function load(): ListColumn[] {
  try {
    const raw = JSON.parse(localStorage.getItem(KEY) ?? 'null') as unknown
    if (Array.isArray(raw)) return LIST_COLUMNS.filter((c) => raw.includes(c))
  } catch {
    // A broken value falls back to the defaults.
  }
  return DEFAULT
}

function loadGroupBy(): GroupBy {
  const raw = localStorage.getItem(GROUP_KEY)
  return GROUP_BYS.find((g) => g === raw) ?? 'none'
}

interface ListColumnsState {
  shown: ListColumn[]
  toggle: (column: ListColumn) => void
  reset: () => void
  /** Group by (OD-159), kept with the columns. */
  groupBy: GroupBy
  setGroupBy: (groupBy: GroupBy) => void
}

/** Kept in this browser, like OneDrive keeps the columns of the list view. */
export const useListColumns = create<ListColumnsState>()((set, get) => ({
  shown: load(),
  toggle: (column) => {
    const now = get().shown
    const shown = LIST_COLUMNS.filter((c) => (c === column ? !now.includes(c) : now.includes(c)))
    localStorage.setItem(KEY, JSON.stringify(shown))
    set({ shown })
  },
  reset: () => {
    localStorage.removeItem(KEY)
    localStorage.removeItem(GROUP_KEY)
    set({ shown: DEFAULT, groupBy: 'none' })
  },
  groupBy: loadGroupBy(),
  setGroupBy: (groupBy) => {
    if (groupBy === 'none') localStorage.removeItem(GROUP_KEY)
    else localStorage.setItem(GROUP_KEY, groupBy)
    set({ groupBy })
  },
}))

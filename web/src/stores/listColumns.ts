import { create } from 'zustand'

/** Columns of the explorer list a person may show or hide (OD-158); the name is always shown. */
export const LIST_COLUMNS = ['owner', 'updatedAt', 'createdAt', 'size', 'type', 'tags'] as const
export type ListColumn = (typeof LIST_COLUMNS)[number]

const KEY = 'bd.listColumns'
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

interface ListColumnsState {
  shown: ListColumn[]
  toggle: (column: ListColumn) => void
  reset: () => void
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
    set({ shown: DEFAULT })
  },
}))

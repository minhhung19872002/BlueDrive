import { useEffect } from 'react'
import { create } from 'zustand'

/**
 * The connection between a "List" web part and "List properties" web parts on the same page (SharePoint's dynamic data, SP-110): the item
 * picked in a list, by list. A List web part only offers picking while a List properties part of that list is on the page.
 */
interface ListSelection {
  selected: Record<string, string>
  consumers: Record<string, number>
  select: (listId: string, itemId: string) => void
  attach: (listId: string) => () => void
}

export const useListSelection = create<ListSelection>((set) => ({
  selected: {},
  consumers: {},
  select: (listId, itemId) => set((s) => ({ selected: { ...s.selected, [listId]: itemId } })),
  attach: (listId) => {
    set((s) => ({ consumers: { ...s.consumers, [listId]: (s.consumers[listId] ?? 0) + 1 } }))
    return () => set((s) => ({ consumers: { ...s.consumers, [listId]: Math.max(0, (s.consumers[listId] ?? 1) - 1) } }))
  },
}))

/** Called by a List properties web part: while it is shown, List web parts of that list let people pick an item. */
export function useListConsumer(listId: string) {
  const attach = useListSelection((s) => s.attach)
  useEffect(() => (listId ? attach(listId) : undefined), [listId, attach])
}

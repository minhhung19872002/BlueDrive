import { create } from 'zustand'

/** The survey card stays as it is while the person moves between the Drive and the site layout. */
export const useNpsStore = create<{ open: boolean; setOpen: (open: boolean) => void }>((set) => ({
  open: false,
  setOpen: (open) => set({ open }),
}))

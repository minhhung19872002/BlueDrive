import { create } from 'zustand'

/** OD-020: the interface's colours — the system's setting (default), or always light / dark. Kept per browser, like the language. */
export type Appearance = 'system' | 'light' | 'dark'

const KEY = 'bd.appearance'
const media = typeof window !== 'undefined' && window.matchMedia ? window.matchMedia('(prefers-color-scheme: dark)') : null

function stored(): Appearance {
  try {
    const v = localStorage.getItem(KEY)
    return v === 'light' || v === 'dark' ? v : 'system'
  } catch {
    return 'system'
  }
}

interface AppearanceState {
  choice: Appearance
  systemDark: boolean
  setChoice: (choice: Appearance) => void
}

/** Marks the page before React paints (no light flash) and whenever the choice or the system changes. */
function apply(dark: boolean) {
  if (typeof document === 'undefined') return
  document.documentElement.dataset.theme = dark ? 'dark' : 'light'
}

export const useAppearance = create<AppearanceState>()((set) => ({
  choice: stored(),
  systemDark: !!media?.matches,
  setChoice: (choice) => {
    try {
      if (choice === 'system') localStorage.removeItem(KEY)
      else localStorage.setItem(KEY, choice)
    } catch {
      // Private mode: the choice holds for this visit.
    }
    set({ choice })
  },
}))

const isDark = (s: Pick<AppearanceState, 'choice' | 'systemDark'>) => s.choice === 'dark' || (s.choice === 'system' && s.systemDark)

apply(isDark(useAppearance.getState()))
useAppearance.subscribe((s) => apply(isDark(s)))
media?.addEventListener('change', (e) => useAppearance.setState({ systemDark: e.matches }))

export function useDarkMode(): boolean {
  return useAppearance(isDark)
}

import { create } from 'zustand'
import type { AuthUser } from '@/types/auth'

/** The signed-in person (from /auth/me); the session itself is the server's HttpOnly cookie. */
interface AuthState {
  user: AuthUser | null
  setUser: (user: AuthUser) => void
  logout: () => void
  hasPerm: (code: string) => boolean
  hasAnyPerm: (codes: string[]) => boolean
}

export const useAuthStore = create<AuthState>()((set, get) => ({
  user: null,
  setUser: (user) => set({ user }),
  logout: () => set({ user: null }),
  hasPerm: (code) => get().user?.permissions?.includes(code) ?? false,
  hasAnyPerm: (codes) => codes.some((c) => get().hasPerm(c)),
}))

/** Non-hook helper for code outside React components. */
export const hasPerm = (code: string): boolean => useAuthStore.getState().hasPerm(code)

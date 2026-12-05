import { useCallback } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { logout as logoutApi } from '@/api/auth'
import { useAuthStore } from '@/stores/auth'

/** Sign out: clear local state and cached queries, then end the BlueDrive and BlueID sessions (the browser leaves the app). */
export function useLogout() {
  const queryClient = useQueryClient()
  const clearSession = useAuthStore((s) => s.logout)

  return useCallback(async () => {
    clearSession()
    queryClient.clear()
    await logoutApi()
  }, [clearSession, queryClient])
}

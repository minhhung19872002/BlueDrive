import { useCallback } from 'react'
import { isBff } from '@/api/identity'
import { useAuthStore } from '@/stores/auth'

/**
 * BlueID mode (step B3): creating, deleting and moving people, groups and units happen in BlueID; the
 * server refuses them. Editing stays allowed where it means BlueDrive roles.
 */
const MANAGED_AT_BLUEID = new Set(['org.upload', 'org.edit', 'org.delete', 'user.upload', 'user.delete', 'usergroup.upload', 'usergroup.delete'])

/** Returns a stable `can(code)` checker bound to the current user's permissions. */
export function useCan(): (code: string) => boolean {
  const permissions = useAuthStore((s) => s.user?.permissions)
  return useCallback(
    (code: string) => (permissions?.includes(code) ?? false) && !(isBff() && MANAGED_AT_BLUEID.has(code)),
    [permissions],
  )
}

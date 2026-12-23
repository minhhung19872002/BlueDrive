import { useEffect, useRef } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { extendVault, getVault, type Vault } from '@/api/vault'
import { qk } from '@/api/queryKeys'
import { useUploadStore } from '@/stores/uploads'
import { useVault } from './useVault'

/** How often the open vault is told that the person is still working. */
const TELL_EVERY = 60_000

/**
 * Keeps the open vault open while the person works (or files are being sent), and takes everything of it off the screen
 * and out of the cache once it is locked — by its button, by the time running out, or from somewhere else.
 */
export default function VaultWatch() {
  const queryClient = useQueryClient()
  const { data } = useVault()
  const open = data?.open ?? false
  const expiresAt = data?.expiresAt ?? null
  const wasOpen = useRef(false)

  useEffect(() => {
    if (wasOpen.current && !open) {
      queryClient.removeQueries({ queryKey: ['content-url'] })
      void queryClient.resetQueries({ queryKey: qk.drive })
    }
    wasOpen.current = open
  }, [open, queryClient])

  useEffect(() => {
    if (!open || !expiresAt) return
    const left = new Date(expiresAt).getTime() - Date.now()
    // The server says whether it is locked: the clock of this machine may be wrong. No answer counts as locked.
    const timer = window.setTimeout(() => {
      queryClient.fetchQuery({ queryKey: qk.vault, queryFn: getVault, staleTime: 0, retry: 0 }).catch(() =>
        queryClient.setQueryData<Vault>(qk.vault, (v) => (v ? { ...v, open: false, expiresAt: null } : v)))
    }, Math.max(0, left) + 500)
    return () => window.clearTimeout(timer)
  }, [open, expiresAt, queryClient])

  useEffect(() => {
    if (!open) return
    let active = false
    const touch = () => {
      active = true
    }
    const events = ['pointerdown', 'keydown', 'wheel', 'touchmove'] as const
    events.forEach((e) => window.addEventListener(e, touch, { passive: true, capture: true }))
    const timer = window.setInterval(() => {
      // Work inside the document editor's frame is not seen from here: a focused frame counts as work.
      const inFrame = document.hasFocus() && document.activeElement instanceof HTMLIFrameElement
      const sending = useUploadStore.getState().tasks.some((t) => ['queued', 'uploading', 'completing'].includes(t.status))
      if (!active && !inFrame && !sending) return
      active = false
      extendVault()
        .then((v) => queryClient.setQueryData(qk.vault, v))
        .catch(() => queryClient.invalidateQueries({ queryKey: qk.vault }))
    }, TELL_EVERY)
    return () => {
      events.forEach((e) => window.removeEventListener(e, touch, { capture: true }))
      window.clearInterval(timer)
    }
  }, [open, queryClient])

  return null
}

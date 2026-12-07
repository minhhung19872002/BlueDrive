import { useEffect, useState, type ReactNode } from 'react'
import { Button, Result, Spin } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getMe } from '@/api/auth'
import { handleSignInHere, popupSignInUrl, SIGNED_IN_CHANNEL } from '@/api/identity'
import { useAuthStore } from '@/stores/auth'

/**
 * The picker's session. It never navigates to BlueID itself: BlueID answers with Cross-Origin-Opener-Policy: same-origin, which would cut
 * this window from the product that opened it (no postMessage back). Signing in happens in a window of its own, which ends on /auth/done
 * and says so on a BroadcastChannel.
 */
export default function PickerSession({ children }: { children: ReactNode }) {
  const { t } = useTranslation()
  const setUser = useAuthStore((s) => s.setUser)
  const [needed, setNeeded] = useState<{ claims?: string } | null>(null)
  const me = useQuery({ queryKey: ['auth', 'me'], queryFn: getMe, retry: false, staleTime: 60_000 })

  useEffect(() => handleSignInHere((claims) => setNeeded({ claims })), [])
  useEffect(() => {
    if (me.data) setUser(me.data)
  }, [me.data, setUser])
  useEffect(() => {
    const channel = new BroadcastChannel(SIGNED_IN_CHANNEL)
    channel.onmessage = (e: MessageEvent<{ type?: string }>) => {
      if (e.data?.type !== 'signed-in') return
      setNeeded(null)
      void me.refetch()
    }
    return () => channel.close()
  }, [me])

  if (me.data) return <>{children}</>
  if (needed || me.isError) {
    return (
      <Result
        status="info"
        title={t('picker.signInTitle')}
        subTitle={t('picker.signInHint')}
        extra={
          <Button type="primary" onClick={() => window.open(popupSignInUrl(needed?.claims), 'bluedrive-signin', 'popup,width=520,height=680')}>
            {t('picker.signIn')}
          </Button>
        }
      />
    )
  }
  return <Spin fullscreen />
}

import { useEffect, type ReactNode } from 'react'
import { Button, Result, Spin } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { isAxiosError } from 'axios'
import { useTranslation } from 'react-i18next'
import { Navigate, useNavigate } from 'react-router-dom'
import { getMe } from '@/api/auth'
import { getErrorMessage } from '@/api/errors'
import { useAuthStore } from '@/stores/auth'

interface RequireAuthProps {
  children: ReactNode
  /** Optional permission code; renders a 403 result when the user lacks it. */
  perm?: string
}

function Forbidden() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  return (
    <Result
      status="403"
      title={t('auth.forbiddenTitle')}
      subTitle={t('auth.forbiddenDescription')}
      extra={
        <Button type="primary" onClick={() => navigate('/')}>
          {t('common.backHome')}
        </Button>
      }
    />
  )
}

function OutsideNetwork({ error, onRetry }: { error: unknown; onRetry: () => void }) {
  const { t } = useTranslation()
  return (
    <Result
      status="403"
      title={t('auth.networkTitle')}
      subTitle={getErrorMessage(error)}
      extra={[
        <Button type="primary" key="retry" onClick={onRetry}>
          {t('auth.networkRetry')}
        </Button>,
        <Button key="out" href="/api/v1/auth/signout">
          {t('header.logout')}
        </Button>,
      ]}
    />
  )
}

/** OD-086: the organisation keeps out devices that are not its own. Signing in again makes BlueID look at the device again. */
function ForeignDevice({ error }: { error: unknown }) {
  const { t } = useTranslation()
  return (
    <Result
      status="403"
      title={t('auth.deviceTitle')}
      subTitle={getErrorMessage(error)}
      extra={[
        <Button type="primary" key="retry" href="/api/v1/auth/signin?returnUrl=%2F">
          {t('auth.deviceRetry')}
        </Button>,
        <Button key="out" href="/api/v1/auth/signout">
          {t('header.logout')}
        </Button>,
      ]}
    />
  )
}

/** The session is the server's cookie (BlueID through the BFF); the person is loaded from /auth/me (a 401 sends the browser to BlueID). */
function BffSession({ children }: { children: ReactNode }) {
  const setUser = useAuthStore((s) => s.setUser)
  const me = useQuery({ queryKey: ['auth', 'me'], queryFn: getMe, retry: false, staleTime: 60_000 })
  useEffect(() => {
    if (me.data) setUser(me.data)
  }, [me.data, setUser])
  // Outside the networks the organisation allows (SP-297): say so instead of waiting for a person who will not come.
  const code = isAxiosError(me.error) ? (me.error.response?.data as { code?: string } | undefined)?.code : undefined
  if (code === 'network_location') return <OutsideNetwork error={me.error} onRetry={() => void me.refetch()} />
  if (code === 'unmanaged_device') return <ForeignDevice error={me.error} />
  if (code === 'wrong_tenant') return <Navigate to="/login?error=wrong_tenant" replace />
  if (!me.data) return <Spin fullscreen />
  return <>{children}</>
}

export default function RequireAuth({ children, perm }: RequireAuthProps) {
  return (
    <BffSession>
      <Guarded perm={perm}>{children}</Guarded>
    </BffSession>
  )
}

function Guarded({ children, perm }: RequireAuthProps) {
  const permissions = useAuthStore((s) => s.user?.permissions)
  if (perm && !permissions?.includes(perm)) return <Forbidden />
  return <>{children}</>
}

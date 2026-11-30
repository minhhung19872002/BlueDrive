import { useEffect, type ReactNode } from 'react'
import { Button, Result, Spin } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Navigate, useLocation, useNavigate } from 'react-router-dom'
import { getMe } from '@/api/auth'
import { isBff } from '@/api/identity'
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

/** BlueID (BFF): the session is the cookie; the person is loaded from /auth/me (a 401 sends the browser to BlueID). */
function BffSession({ children }: { children: ReactNode }) {
  const setUser = useAuthStore((s) => s.setUser)
  const me = useQuery({ queryKey: ['auth', 'me'], queryFn: getMe, retry: false, staleTime: 60_000 })
  useEffect(() => {
    if (me.data) setUser(me.data)
  }, [me.data, setUser])
  if (!me.data) return <Spin fullscreen />
  return <>{children}</>
}

export default function RequireAuth({ children, perm }: RequireAuthProps) {
  if (isBff()) return <BffSession><Guarded perm={perm}>{children}</Guarded></BffSession>
  return <LocalSession perm={perm}>{children}</LocalSession>
}

function Guarded({ children, perm }: RequireAuthProps) {
  const permissions = useAuthStore((s) => s.user?.permissions)
  if (perm && !permissions?.includes(perm)) return <Forbidden />
  return <>{children}</>
}

function LocalSession({ children, perm }: RequireAuthProps) {
  const token = useAuthStore((s) => s.accessToken)
  const permissions = useAuthStore((s) => s.user?.permissions)
  const mustChangePassword = useAuthStore((s) => s.user?.mustChangePassword)
  const location = useLocation()

  if (!token) {
    return <Navigate to="/login" replace state={{ from: location }} />
  }
  // Every API except change-password returns 403 until the password is changed.
  if (mustChangePassword && location.pathname !== '/change-password') {
    return <Navigate to="/change-password" replace />
  }
  if (perm && !permissions?.includes(perm)) {
    return <Forbidden />
  }
  return <>{children}</>
}

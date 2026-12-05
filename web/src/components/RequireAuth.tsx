import { useEffect, type ReactNode } from 'react'
import { Button, Result, Spin } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { getMe } from '@/api/auth'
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

/** The session is the server's cookie (BlueID through the BFF); the person is loaded from /auth/me (a 401 sends the browser to BlueID). */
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

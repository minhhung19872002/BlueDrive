import { Button, Result } from 'antd'
import { useTranslation } from 'react-i18next'
import { Navigate, useSearchParams } from 'react-router-dom'

/**
 * BlueID signed the person in but BlueDrive didn't let them in, or the sign-in broke: say why. Going home from here would start the
 * sign-in again, and with BlueID's session still there it would go round for ever. The server sends a code, never text to show.
 */
export default function SignInFailedPage() {
  const { t } = useTranslation()
  const [params] = useSearchParams()
  const error = params.get('error')
  // Sign-in is BlueID's: old links to the former sign-in page land on the home page (which signs in first).
  if (!error) return <Navigate to="/" replace />
  const reason = error === 'not_licensed' ? 'notLicensed' : error === 'no_organization' ? 'noOrganization' : 'signInFailed'
  return (
    <Result
      status={reason === 'signInFailed' ? 'warning' : '403'}
      title={t(`auth.${reason}Title`)}
      subTitle={t(`auth.${reason}Description`)}
      extra={[
        <Button type="primary" key="retry" href="/api/v1/auth/signin?returnUrl=%2F">
          {t('auth.networkRetry')}
        </Button>,
        <Button key="out" href="/api/v1/auth/signout">
          {t('auth.otherAccount')}
        </Button>,
      ]}
    />
  )
}

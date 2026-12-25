import { useState } from 'react'
import { Button, Result, Typography } from 'antd'
import { useTranslation } from 'react-i18next'
import { Navigate, useSearchParams } from 'react-router-dom'
import { blueIdDirectoryUrl } from '@/api/identity'

/**
 * BlueID signed the person in but BlueDrive didn't let them in, or the sign-in broke: say why. Going home from here would start the
 * sign-in again, and with BlueID's session still there it would go round for ever. The server sends a code, never text to show.
 */
export default function SignInFailedPage() {
  const { t, i18n } = useTranslation()
  const [checkedAt] = useState(() => new Date())
  const [params] = useSearchParams()
  const error = params.get('error')
  // Sign-in is BlueID's: old links to the former sign-in page land on the home page (which signs in first).
  if (!error) return <Navigate to="/" replace />
  const reason = error === 'not_licensed' ? 'notLicensed' : error === 'no_organization' ? 'noOrganization' : 'signInFailed'
  // The server only follows a path of its own.
  const signIn = `/api/v1/auth/signin?${new URLSearchParams({ returnUrl: params.get('returnUrl') ?? '/' }).toString()}`
  const directory = blueIdDirectoryUrl()
  return (
    <Result
      status={reason === 'signInFailed' ? 'warning' : '403'}
      title={t(`auth.${reason}Title`)}
      subTitle={
        reason === 'notLicensed' ? (
          <>
            {t('auth.notLicensedDescription')}
            <br />
            {/* Trying again passes through BlueID and lands here again: the time shows that it was checked. */}
            <Typography.Text type="secondary" role="status">
              {t('auth.licenseChecked', { time: checkedAt.toLocaleTimeString(i18n.language) })}
            </Typography.Text>
          </>
        ) : (
          t(`auth.${reason}Description`)
        )
      }
      extra={[
        <Button type="primary" key="retry" href={signIn}>
          {t(reason === 'notLicensed' ? 'auth.licenseCheckAgain' : 'auth.networkRetry')}
        </Button>,
        <Button key="out" href={`${signIn}&otherAccount=true`}>
          {t('auth.otherAccount')}
        </Button>,
        // An administrator refused here is the one who can assign the license.
        reason === 'notLicensed' && directory && (
          <Button type="link" key="directory" href={directory} target="_blank" rel="noreferrer">
            {t('auth.assignLicense')}
          </Button>
        ),
      ]}
    />
  )
}

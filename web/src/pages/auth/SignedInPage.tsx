import { useEffect } from 'react'
import { Result } from 'antd'
import { useTranslation } from 'react-i18next'
import { SIGNED_IN_CHANNEL } from '@/api/identity'

/** End of a sign-in made in a window of its own (the file picker's): tells the waiting page, then closes. */
export default function SignedInPage() {
  const { t } = useTranslation()
  useEffect(() => {
    const channel = new BroadcastChannel(SIGNED_IN_CHANNEL)
    channel.postMessage({ type: 'signed-in' })
    channel.close()
    window.close()
  }, [])
  return <Result status="success" title={t('picker.signedIn')} />
}

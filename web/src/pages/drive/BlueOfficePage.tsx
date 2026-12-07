import { useEffect, useRef } from 'react'
import { Button, Flex, Result, Spin, Typography } from 'antd'
import { CloseOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { getErrorMessage } from '@/api/errors'
import { launchBlueOffice } from '@/api/office'

/**
 * The WOPI host page (BlueOffice docs/wopi-bluedrive.md 3): the access token is posted into the iframe as a form — never in a URL — and the
 * BlueOffice editor runs inside it. Closing goes back to where the person came from.
 */
export default function BlueOfficePage() {
  const { t } = useTranslation()
  const { id = '' } = useParams()
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const form = useRef<HTMLFormElement>(null)
  const launch = useQuery({
    queryKey: ['blueoffice', 'launch', id, params.get('action')],
    queryFn: () => launchBlueOffice(id, params.get('action') === 'view' ? 'view' : undefined),
    staleTime: Infinity,
    gcTime: 0,
    retry: false,
  })

  useEffect(() => {
    if (launch.data) form.current?.submit()
  }, [launch.data])

  const close = () => (window.history.length > 1 ? navigate(-1) : navigate(`/files/${id}`))

  if (launch.isError) {
    return <Result status="warning" title={t('blueOffice.failed')} subTitle={getErrorMessage(launch.error)} extra={<Button onClick={close}>{t('common.close')}</Button>} />
  }
  return (
    <Flex vertical style={{ height: '100vh' }}>
      <Flex align="center" justify="space-between" style={{ padding: '4px 12px', borderBottom: '1px solid rgba(5,5,5,0.06)' }}>
        <Typography.Text strong>{launch.data?.app ?? 'BlueOffice'}</Typography.Text>
        <Button type="text" icon={<CloseOutlined />} onClick={close} aria-label={t('common.close')} />
      </Flex>
      {!launch.data ? <Flex flex={1} align="center" justify="center"><Spin /></Flex> : (
        <>
          <form ref={form} method="post" action={launch.data.actionUrl} target="blueoffice-frame" style={{ display: 'none' }}>
            <input type="hidden" name="access_token" value={launch.data.accessToken} />
            <input type="hidden" name="access_token_ttl" value={String(launch.data.accessTokenTtl)} />
          </form>
          <iframe name="blueoffice-frame" title={launch.data.app} style={{ flex: 1, border: 0, width: '100%' }} allow="clipboard-read; clipboard-write; fullscreen" />
        </>
      )}
    </Flex>
  )
}

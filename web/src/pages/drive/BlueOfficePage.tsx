import { useEffect, useRef, useState } from 'react'
import { Button, Flex, Result, Spin, Typography } from 'antd'
import { CloseOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import VaultWatch from '@/features/drive/vault/VaultWatch'
import { useTranslation } from 'react-i18next'
import { Navigate, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { isAxiosError } from 'axios'
import { getErrorMessage, type ProblemDetails } from '@/api/errors'
import { getFile } from '@/api/drive'
import { launchBlueOffice } from '@/api/office'
import { editorUrl } from '@/features/office/officeFiles'
import ShareDialog from '@/features/sharing/ShareDialog'

/** A WOPI PostMessage message (strings on the wire: { MessageId, SendTime, Values }). */
interface WopiMessage {
  MessageId?: string
  Values?: Record<string, unknown>
}

function parseMessage(data: unknown): WopiMessage | null {
  try {
    const m = typeof data === 'string' ? (JSON.parse(data) as unknown) : data
    return m && typeof m === 'object' && typeof (m as WopiMessage).MessageId === 'string' ? (m as WopiMessage) : null
  } catch {
    return null
  }
}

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
  const frame = useRef<HTMLIFrameElement>(null)
  const greeting = useRef<ReturnType<typeof setInterval> | undefined>(undefined)
  const [sharing, setSharing] = useState(false)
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
  const queryClient = useQueryClient()
  const file = useQuery({ queryKey: ['file', id], queryFn: () => getFile(id), enabled: sharing })

  // WOPI PostMessage (CheckFileInfo sends PostMessageOrigin): only messages of the editor's own frame and origin are read.
  const editorOrigin = launch.data ? new URL(launch.data.actionUrl).origin : null
  useEffect(() => {
    if (!editorOrigin) return
    const onMessage = (e: MessageEvent) => {
      if (e.origin !== editorOrigin || e.source !== frame.current?.contentWindow) return
      const m = parseMessage(e.data)
      if (!m) return
      clearInterval(greeting.current)
      if (m.MessageId === 'UI_Close') void (window.history.length > 1 ? navigate(-1) : navigate(`/files/${id}`))
      else if (m.MessageId === 'UI_Sharing') setSharing(true)
      else if (m.MessageId === 'UI_FileVersions') navigate(`/files/${id}?tab=versions`)
      // Renamed in the editor (RENAME_FILE): the file's name and its folder list are stale.
      else if (m.MessageId === 'File_Rename') void queryClient.invalidateQueries()
      // The access token ends soon (a document open all day): a new one, without loading the page again. Not given: the editor says so.
      else if (m.MessageId === 'App_TokenExpiring')
        launchBlueOffice(id, params.get('action') === 'view' ? 'view' : undefined)
          .then((next) =>
            frame.current?.contentWindow?.postMessage(
              JSON.stringify({ MessageId: 'Host_AccessToken', SendTime: Date.now(), Values: { AccessToken: next.accessToken, AccessTokenTtl: next.accessTokenTtl } }),
              editorOrigin,
            ),
          )
          .catch(() => undefined)
    }
    window.addEventListener('message', onMessage)
    return () => window.removeEventListener('message', onMessage)
  }, [editorOrigin, id, navigate, params, queryClient])

  useEffect(() => () => clearInterval(greeting.current), [])

  /**
   * The editor may talk to the host from now on. It listens only once the document is open, later than the frame's load event, and keeps
   * its messages until it hears this: said again every second until its first message.
   */
  const ready = () => {
    if (!editorOrigin) return
    const greet = () =>
      frame.current?.contentWindow?.postMessage(JSON.stringify({ MessageId: 'Host_PostmessageReady', SendTime: Date.now(), Values: {} }), editorOrigin)
    clearInterval(greeting.current)
    greet()
    greeting.current = setInterval(greet, 1_000)
  }

  // Not a file for BlueOffice (its type, a watermark), or BlueOffice is down: the built-in editor.
  const code = isAxiosError<ProblemDetails>(launch.error) ? launch.error.response?.data?.code : undefined
  if (code === 'office_not_supported' || code === 'office_unavailable' || code === 'office_not_configured')
    return <Navigate to={editorUrl(id, params.get('action') === 'view')} replace />
  if (launch.isError) {
    return <Result status="warning" title={t('blueOffice.failed')} subTitle={getErrorMessage(launch.error)} extra={<Button onClick={close}>{t('common.close')}</Button>} />
  }
  return (
    <Flex vertical style={{ height: '100vh' }}>
      <VaultWatch />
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
          <iframe ref={frame} name="blueoffice-frame" title={launch.data.app} style={{ flex: 1, border: 0, width: '100%' }} allow="clipboard-read; clipboard-write; fullscreen"
            onLoad={ready} />
        </>
      )}
      {sharing && file.data && (
        <ShareDialog
          target={{ type: 'file', id: file.data.id, name: file.data.name, canDownload: file.data.access.canDownload, canEdit: file.data.access.canEdit, workspaceId: file.data.workspaceId }}
          onClose={() => setSharing(false)}
        />
      )}
    </Flex>
  )
}

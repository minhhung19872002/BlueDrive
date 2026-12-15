import { useState } from 'react'
import { Button, Form, Input, Progress, Result, Spin, Typography, Upload } from 'antd'
import { CheckCircleFilled, CloseCircleFilled, InboxOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useParams } from 'react-router-dom'
import { errorStatus } from '@/api/formErrors'
import { getErrorMessage } from '@/api/errors'
import { getFileRequest, sendToFileRequest } from '@/api/publicShare'
import { useBranding } from '@/hooks/useLookups'
import { formatBytes, formatDateTime } from '@/utils/format'

interface Pick {
  uid: string
  file: File
  percent: number
  state: 'waiting' | 'sending' | 'sent' | 'failed'
  savedAs?: string
  error?: string
}

/**
 * Public page /r/:token — OneDrive's "Request files" seen by whoever got the link (OD-051): their name and the files, nothing of the folder.
 * Files go one after another; one that fails is marked and the rest still go.
 */
export default function FileRequestPage() {
  const { token = '' } = useParams<{ token: string }>()
  const { t } = useTranslation()
  const branding = useBranding()
  const info = useQuery({ queryKey: ['file-request', token], queryFn: () => getFileRequest(token), retry: 0 })
  const [picks, setPicks] = useState<Pick[]>([])
  const [sending, setSending] = useState(false)
  const [finished, setFinished] = useState(false)

  const update = (uid: string, patch: Partial<Pick>) => setPicks((all) => all.map((p) => (p.uid === uid ? { ...p, ...patch } : p)))

  const send = async (sender: string) => {
    setSending(true)
    for (const p of picks.filter((x) => x.state === 'waiting' || x.state === 'failed')) {
      update(p.uid, { state: 'sending', percent: 0, error: undefined })
      try {
        const r = await sendToFileRequest(token, p.file, sender.trim(), (percent) => update(p.uid, { percent }))
        update(p.uid, { state: 'sent', percent: 100, savedAs: r.name })
      } catch (e) {
        update(p.uid, { state: 'failed', error: getErrorMessage(e) })
      }
    }
    setSending(false)
    setFinished(true)
  }

  const data = info.data
  const allSent = finished && picks.length > 0 && picks.every((p) => p.state === 'sent')
  let body
  if (info.isLoading) body = <Spin size="large" />
  else if (info.isError) {
    const status = errorStatus(info.error)
    body = (
      <Result
        status={status === 404 ? '404' : 'warning'}
        title={status === 410 ? t('fileRequest.public.goneTitle') : status === 404 ? t('publicShare.notFoundTitle') : t('publicShare.errorTitle')}
        subTitle={getErrorMessage(info.error, { 404: t('publicShare.notFound') })}
      />
    )
  } else if (data && allSent)
    body = (
      <Result
        status="success"
        title={t('fileRequest.public.sentTitle', { count: picks.length })}
        subTitle={t('fileRequest.public.sentHint', { name: data.requestedByName })}
        extra={
          <Button
            onClick={() => {
              setPicks([])
              setFinished(false)
            }}
          >
            {t('fileRequest.public.sendMore')}
          </Button>
        }
      />
    )
  else if (data)
    body = (
      <div className="bd-file-request">
        <Typography.Title level={1} style={{ fontSize: 22, marginTop: 0 }}>
          {t('fileRequest.public.title', { folder: data.folderName })}
        </Typography.Title>
        <Typography.Paragraph type="secondary">
          {t('fileRequest.public.hint', { name: data.requestedByName })}
          {data.expiresAt && <> {t('fileRequest.public.until', { date: formatDateTime(data.expiresAt) })}</>}
        </Typography.Paragraph>
        <Form<{ sender: string }> layout="vertical" onFinish={(v) => void send(v.sender)} requiredMark={false}>
          <Form.Item label={t('fileRequest.public.yourName')} name="sender" rules={[{ required: true, whitespace: true, message: t('fileRequest.public.nameRequired') }]}>
            <Input maxLength={100} autoComplete="name" disabled={sending} />
          </Form.Item>
          <Form.Item label={t('fileRequest.public.files')} required>
            <Upload.Dragger
              multiple
              disabled={sending}
              showUploadList={false}
              beforeUpload={(file) => {
                setFinished(false)
                setPicks((all) => [...all, { uid: file.uid, file, percent: 0, state: 'waiting' }])
                return false
              }}
            >
              <p className="ant-upload-drag-icon">
                <InboxOutlined />
              </p>
              <p className="ant-upload-text">{t('fileRequest.public.drop')}</p>
            </Upload.Dragger>
          </Form.Item>
          {picks.length > 0 && (
            <ul className="bd-file-request-list" aria-label={t('fileRequest.public.files')}>
              {picks.map((p) => (
                <li key={p.uid}>
                  <div className="bd-file-request-row">
                    {p.state === 'sent' ? (
                      <CheckCircleFilled style={{ color: 'var(--ant-color-success)' }} aria-label={t('fileRequest.public.sent')} />
                    ) : p.state === 'failed' ? (
                      <CloseCircleFilled style={{ color: 'var(--ant-color-error)' }} aria-label={t('fileRequest.public.failed')} />
                    ) : null}
                    <Typography.Text ellipsis style={{ flex: 1, minWidth: 0 }}>{p.savedAs ?? p.file.name}</Typography.Text>
                    <Typography.Text type="secondary" style={{ fontSize: 12, flex: 'none' }}>{formatBytes(p.file.size)}</Typography.Text>
                    {p.state !== 'sending' && p.state !== 'sent' && !sending && (
                      <Button type="link" size="small" onClick={() => setPicks((all) => all.filter((x) => x.uid !== p.uid))}>
                        {t('fileRequest.public.remove')}
                      </Button>
                    )}
                  </div>
                  {p.state === 'sending' && <Progress percent={p.percent} size="small" />}
                  {p.error && <Typography.Text type="danger" style={{ fontSize: 12 }}>{p.error}</Typography.Text>}
                </li>
              ))}
            </ul>
          )}
          <Button
            type="primary"
            htmlType="submit"
            loading={sending}
            disabled={!picks.some((p) => p.state === 'waiting' || p.state === 'failed')}
          >
            {t('fileRequest.public.upload')}
          </Button>
        </Form>
        <Typography.Paragraph type="secondary" style={{ fontSize: 12, marginTop: 16, marginBottom: 0 }}>
          {t('fileRequest.public.privacy')}
        </Typography.Paragraph>
      </div>
    )

  return (
    <div className="bd-public">
      <header className="bd-public-header">
        <Link to="/" className="bd-logo">
          <img src={branding.data?.logoUrl || '/logo.svg'} alt="" width={28} height={28} style={{ objectFit: 'contain' }} />
          <span className="bd-logo-text">{branding.data?.appName || t('common.appName')}</span>
        </Link>
        {data && (
          <div className="bd-public-meta">
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t('fileRequest.public.requestedBy', { name: data.requestedByName })}
              {data.organizationName && ` · ${data.organizationName}`}
            </Typography.Text>
          </div>
        )}
      </header>
      <main className="bd-public-main">{body}</main>
    </div>
  )
}

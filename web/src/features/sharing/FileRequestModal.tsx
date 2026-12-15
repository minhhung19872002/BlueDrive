import { App, Button, Input, Modal, Result, Skeleton, Space, Typography } from 'antd'
import { CopyOutlined, InboxOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getErrorMessage } from '@/api/errors'
import { qk } from '@/api/queryKeys'
import { absoluteShareUrl, createFileRequest, listFileRequests, revokeShareLink } from '@/api/sharing'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatDateTime } from '@/utils/format'
import { copyText } from '@/utils/clipboard'

/**
 * OneDrive's "Request files" (OD-051): a link anyone can use to send files into the folder, without seeing what is in it. An open request
 * is shown again rather than a second one made; "Stop requesting" ends it.
 */
export default function FileRequestModal({ folder, onClose }: { folder: { id: string; name: string }; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const key = [...qk.shareLinks('folder', folder.id), 'requests']
  const requests = useQuery({ queryKey: key, queryFn: () => listFileRequests(folder.id) })
  const open = (requests.data ?? []).filter((l) => l.status === 'active' && !!l.url).sort((a, b) => b.createdAt.localeCompare(a.createdAt))[0]
  const refresh = () => qc.invalidateQueries({ queryKey: qk.shareLinks('folder', folder.id) })
  const create = useApiMutation(() => createFileRequest(folder.id), { onSuccess: refresh })
  const stop = useApiMutation((id: string) => revokeShareLink(id), { onSuccess: () => { message.success(t('fileRequest.stopped')); return refresh() } })
  const url = open ? absoluteShareUrl(open.url) : ''

  const copy = async () => {
    if (await copyText(url)) message.success(t('sharing.linkCopiedTitle'))
    else message.error(t('sharing.copyLinkFailed'))
  }

  let body
  if (requests.isLoading) body = <Skeleton active paragraph={{ rows: 2 }} />
  else if (requests.isError) body = <Result status="warning" title={getErrorMessage(requests.error)} />
  else if (!open)
    body = (
      <Space orientation="vertical" size={12} style={{ width: '100%' }}>
        <Typography.Paragraph style={{ marginBottom: 0 }}>{t('fileRequest.intro', { name: folder.name })}</Typography.Paragraph>
        <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>{t('fileRequest.privacy')}</Typography.Paragraph>
      </Space>
    )
  else
    body = (
      <Space orientation="vertical" size={12} style={{ width: '100%' }}>
        <Typography.Paragraph style={{ marginBottom: 0 }}>{t('fileRequest.ready', { name: folder.name })}</Typography.Paragraph>
        <Space.Compact style={{ width: '100%' }}>
          <Input readOnly value={url} aria-label={t('fileRequest.linkLabel')} onFocus={(e) => e.currentTarget.select()} />
          <Button icon={<CopyOutlined />} onClick={() => void copy()}>
            {t('sharing.copyLink')}
          </Button>
        </Space.Compact>
        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
          {open.expiresAt ? t('sharing.expiresOn', { date: formatDateTime(open.expiresAt) }) : t('sharing.noExpiry')}
          {' · '}
          {t('fileRequest.received', { count: open.accessCount })}
        </Typography.Text>
      </Space>
    )

  return (
    <Modal
      open
      title={
        <Space>
          <InboxOutlined />
          <Typography.Text strong ellipsis style={{ maxWidth: 360 }}>{t('fileRequest.title', { name: folder.name })}</Typography.Text>
        </Space>
      }
      onCancel={onClose}
      destroyOnHidden
      footer={
        open ? (
          <Space wrap>
            <Button danger loading={stop.isPending} onClick={() => stop.mutate(open.id)}>{t('fileRequest.stop')}</Button>
            <Button type="primary" onClick={onClose}>{t('common.close')}</Button>
          </Space>
        ) : (
          <Space wrap>
            <Button onClick={onClose}>{t('common.cancel')}</Button>
            <Button type="primary" loading={create.isPending} disabled={!requests.isSuccess} onClick={() => create.mutate()}>
              {t('fileRequest.create')}
            </Button>
          </Space>
        )
      }
    >
      {body}
    </Modal>
  )
}

import { App, Button, Input, Space, Table, Tag } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { cancelSiteRequest, decideSiteRequest, listSiteRequests, siteKeys, type SiteRequest } from '@/api/sites'
import PageHeader from '@/components/PageHeader'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatDateTime } from '@/utils/format'

const STATUS_COLORS: Record<SiteRequest['status'], string> = { pending: 'gold', approved: 'green', rejected: 'red', cancelled: 'default' }

/** Site creation requests (S-106): my requests, or (administrators) those waiting for a decision. */
export default function SiteRequestsPage({ pending }: { pending: boolean }) {
  const { t } = useTranslation()
  const { modal } = App.useApp()
  const [note, setNote] = useState('')
  const rows = useQuery({ queryKey: siteKeys.requests(pending), queryFn: () => listSiteRequests(pending) })
  const decide = useApiMutation((v: { id: string; approve: boolean; note?: string }) => decideSiteRequest(v.id, v.approve, v.note), {
    successMessage: (_, v) => (v.approve ? t('sites.requests.approved') : t('sites.requests.rejected')),
    invalidate: [siteKeys.all],
  })
  const cancel = useApiMutation((id: string) => cancelSiteRequest(id), { successMessage: t('sites.requests.cancelled'), invalidate: [siteKeys.all] })

  const ask = (r: SiteRequest, approve: boolean) => {
    setNote('')
    modal.confirm({
      title: approve ? t('sites.requests.approveTitle', { name: r.title }) : t('sites.requests.rejectTitle', { name: r.title }),
      content: <Input.TextArea rows={3} placeholder={t('sites.requests.note')} onChange={(e) => setNote(e.target.value)} />,
      okText: approve ? t('sites.requests.approve') : t('sites.requests.reject'),
      okButtonProps: { danger: !approve },
      cancelText: t('common.cancel'),
      onOk: () => decide.mutateAsync({ id: r.id, approve, note: note || undefined }).catch(() => undefined),
    })
  }

  return (
    <>
      <PageHeader title={pending ? t('sites.requests.pendingTitle') : t('sites.requests.mine')} description={t('sites.requests.hint')} />
      <Table<SiteRequest>
        rowKey="id"
        loading={rows.isLoading}
        dataSource={rows.data ?? []}
        scroll={{ x: 800 }}
        columns={[
          { title: t('sites.create.name'), dataIndex: 'title', render: (v: string, r) => (r.siteId && r.status === 'approved' ? <Link to={`/sites/${r.alias}`}>{v}</Link> : v) },
          { title: t('sites.create.address'), dataIndex: 'alias', render: (v: string) => `/sites/${v}` },
          { title: t('sites.type'), dataIndex: 'type', render: (v: string) => t(`sites.types.${v}`) },
          ...(pending ? [{ title: t('sites.requests.requester'), dataIndex: 'requesterName' }] : []),
          { title: t('sites.create.reason'), dataIndex: 'reason', ellipsis: true },
          { title: t('sites.requests.createdAt'), dataIndex: 'createdAt', render: (v: string) => formatDateTime(v) },
          { title: t('sites.requests.status'), dataIndex: 'status', render: (v: SiteRequest['status']) => <Tag color={STATUS_COLORS[v]}>{t(`sites.requests.statuses.${v}`)}</Tag> },
          { title: t('sites.requests.note'), dataIndex: 'decisionNote', ellipsis: true },
          {
            title: '',
            key: 'actions',
            render: (_: unknown, r) =>
              r.status !== 'pending' ? null : pending ? (
                <Space>
                  <Button size="small" type="primary" onClick={() => ask(r, true)}>
                    {t('sites.requests.approve')}
                  </Button>
                  <Button size="small" danger onClick={() => ask(r, false)}>
                    {t('sites.requests.reject')}
                  </Button>
                </Space>
              ) : (
                <Button size="small" onClick={() => cancel.mutate(r.id)}>
                  {t('sites.requests.cancel')}
                </Button>
              ),
          },
        ]}
      />
    </>
  )
}

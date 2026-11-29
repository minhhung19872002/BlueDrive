import { useState } from 'react'
import { Alert, Button, Input, Space, Statistic, Table, Tag, Typography } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import dayjs from 'dayjs'
import { confirmAccessReview, siteAccessList, siteAccessReviews } from '@/api/siteAdmin'
import type { Site } from '@/api/sites'
import { useApiMutation } from '@/hooks/useApiMutation'

/** Site owners: who has access to the site (spec 7.5 "rà soát quyền truy cập site") and confirmation of a pending review. */
export default function SiteAccessReviewTab({ site }: { site: Site }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const access = useQuery({ queryKey: ['site-access', site.id], queryFn: () => siteAccessList(site.id) })
  const reviews = useQuery({ queryKey: ['site-access-reviews', site.id], queryFn: () => siteAccessReviews(site.id) })
  const pending = reviews.data?.find((r) => r.status === 'pending')
  const [note, setNote] = useState('')
  const confirm = useApiMutation(() => confirmAccessReview(pending!.id, note), {
    successMessage: t('siteAdmin.reviewConfirmed'),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['site-access-reviews', site.id] }),
  })
  return (
    <Space direction="vertical" style={{ width: '100%' }} size="middle">
      {pending && (
        <Alert
          type="warning"
          showIcon
          message={t('siteAdmin.reviewPending', { date: dayjs(pending.dueAt).format('L') })}
          description={
            <Space direction="vertical" style={{ width: '100%' }}>
              <Typography.Text>{t('siteAdmin.reviewHowTo')}</Typography.Text>
              <Input.TextArea rows={2} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} placeholder={t('siteAdmin.note')} />
              <Button type="primary" loading={confirm.isPending} onClick={() => confirm.mutate()}>{t('siteAdmin.confirmReview')}</Button>
            </Space>
          }
        />
      )}
      {access.data && (
        <Space size="large" wrap>
          <Statistic title={t('siteAdmin.accessEntries')} value={access.data.entries.length} />
          <Statistic title={t('siteAdmin.guests')} value={access.data.guestCount} />
          <Statistic title={t('siteAdmin.uniqueItems')} value={access.data.itemsWithUniquePermissions} />
          <Statistic title={t('siteAdmin.anyoneLinks')} value={access.data.openAnyoneLinks} />
        </Space>
      )}
      <Table
        rowKey={(r) => `${r.principalId}:${r.level}`}
        size="small"
        loading={access.isLoading}
        dataSource={access.data?.entries ?? []}
        pagination={{ pageSize: 50 }}
        columns={[
          { title: t('siteAdmin.who'), render: (_, r) => <>{r.name}{r.isGuest && <Tag color="orange" style={{ marginLeft: 6 }}>{t('siteAdmin.guest')}</Tag>}</> },
          { title: t('siteAdmin.principalKind'), dataIndex: 'kind' },
          { title: t('siteAdmin.level'), dataIndex: 'level' },
          { title: t('siteAdmin.expires'), render: (_, r) => (r.expiresAt ? dayjs(r.expiresAt).format('L') : '') },
        ]}
      />
      <Typography.Text type="secondary">{t('siteAdmin.changeInPermissions')}</Typography.Text>
      {(reviews.data ?? []).filter((r) => r.status !== 'pending').length > 0 && (
        <Table
          rowKey="id"
          size="small"
          pagination={false}
          dataSource={(reviews.data ?? []).filter((r) => r.status !== 'pending')}
          columns={[
            { title: t('siteAdmin.started'), render: (_, r) => dayjs(r.createdAt).format('L') },
            { title: t('siteAdmin.reviewStatus'), render: (_, r) => t(`siteAdmin.reviewStatuses.${r.status}`) },
            { title: t('siteAdmin.confirmedBy'), render: (_, r) => (r.decidedBy ? `${r.decidedBy} · ${dayjs(r.decidedAt).format('L')}` : '') },
            { title: t('siteAdmin.note'), dataIndex: 'note' },
          ]}
        />
      )}
    </Space>
  )
}

import { useState } from 'react'
import { Alert, Button, Card, Checkbox, Form, Input, InputNumber, Modal, Popconfirm, Select, Space, Table, Tag, Typography } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import dayjs from 'dayjs'
import { listSites } from '@/api/sites'
import { APP_SCOPES, createAppToken, listAppTokens, revokeAppToken } from '@/api/webparts'
import PageHeader from '@/components/PageHeader'
import { useApiMutation } from '@/hooks/useApiMutation'

/** Personal API tokens for the BlueSite public API (Phase 10). */
export default function DeveloperScreen() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const tokens = useQuery({ queryKey: ['app-tokens'], queryFn: listAppTokens })
  const sites = useQuery({ queryKey: ['developer-sites'], queryFn: () => listSites('all') })
  const [name, setName] = useState('')
  const [scopes, setScopes] = useState<string[]>(['sites.read', 'lists.read'])
  const [siteIds, setSiteIds] = useState<string[]>([])
  const [days, setDays] = useState(90)
  const [created, setCreated] = useState<string | null>(null)
  const create = useApiMutation(() => createAppToken({ name, scopes, siteIds, days }), {
    onSuccess: (r) => {
      setCreated(r.token)
      setName('')
      void qc.invalidateQueries({ queryKey: ['app-tokens'] })
    },
  })
  const revoke = useApiMutation((id: string) => revokeAppToken(id), {
    successMessage: t('siteAdmin.developer.revoked'),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['app-tokens'] }),
  })
  return (
    <>
      <PageHeader title={t('siteAdmin.developer.title')} description={t('siteAdmin.developer.description')} />
      <Space direction="vertical" style={{ width: '100%' }} size="large">
        <Card title={t('siteAdmin.developer.newToken')}>
          <Form layout="vertical" style={{ maxWidth: 640 }}>
            <Form.Item label={t('siteAdmin.developer.name')} required>
              <Input value={name} onChange={(e) => setName(e.target.value)} maxLength={100} />
            </Form.Item>
            <Form.Item label={t('siteAdmin.webparts.scopes')} required>
              <Checkbox.Group value={scopes} onChange={(v) => setScopes(v as string[])} options={APP_SCOPES.map((s) => ({ value: s, label: `${s} — ${t(`siteAdmin.developer.scopes.${s.replace('.', '_')}`)}` }))} />
            </Form.Item>
            <Form.Item label={t('siteAdmin.developer.sites')} extra={t('siteAdmin.developer.sitesHint')}>
              <Select mode="multiple" value={siteIds} onChange={setSiteIds} optionFilterProp="label" options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.title }))} />
            </Form.Item>
            <Form.Item label={t('siteAdmin.developer.days')}>
              <InputNumber min={1} max={365} value={days} onChange={(v) => setDays(v ?? 90)} />
            </Form.Item>
            <Button type="primary" disabled={!name.trim() || scopes.length === 0} loading={create.isPending} onClick={() => create.mutate()}>
              {t('siteAdmin.developer.create')}
            </Button>
          </Form>
        </Card>
        <Card title={t('siteAdmin.developer.tokens')}>
          <Table
            rowKey="id"
            size="small"
            loading={tokens.isLoading}
            dataSource={tokens.data ?? []}
            pagination={false}
            columns={[
              { title: t('siteAdmin.developer.name'), render: (_, r) => <>{r.name} <Typography.Text type="secondary" code>{r.prefix}…</Typography.Text></> },
              { title: t('siteAdmin.webparts.scopes'), render: (_, r) => r.scopes.map((s) => <Tag key={s}>{s}</Tag>) },
              { title: t('siteAdmin.developer.sites'), render: (_, r) => (r.siteIds.length ? r.siteIds.length : t('siteAdmin.developer.allSites')) },
              { title: t('siteAdmin.expires'), render: (_, r) => dayjs(r.expiresAt).format('L') },
              { title: t('siteAdmin.developer.lastUsed'), render: (_, r) => (r.lastUsedAt ? dayjs(r.lastUsedAt).format('L LT') : '—') },
              {
                title: '',
                render: (_, r) =>
                  r.revoked ? (
                    <Tag>{t('siteAdmin.developer.revoked')}</Tag>
                  ) : (
                    <Popconfirm title={t('siteAdmin.developer.revokeConfirm')} onConfirm={() => revoke.mutate(r.id)}>
                      <Button size="small" danger>{t('siteAdmin.developer.revoke')}</Button>
                    </Popconfirm>
                  ),
              },
            ]}
          />
        </Card>
      </Space>
      <Modal open={created !== null} onCancel={() => setCreated(null)} onOk={() => setCreated(null)} cancelButtonProps={{ style: { display: 'none' } }} title={t('siteAdmin.developer.createdTitle')}>
        <Alert type="warning" showIcon message={t('siteAdmin.developer.copyNow')} style={{ marginBottom: 12 }} />
        <Typography.Paragraph copyable code style={{ wordBreak: 'break-all' }}>{created}</Typography.Paragraph>
      </Modal>
    </>
  )
}

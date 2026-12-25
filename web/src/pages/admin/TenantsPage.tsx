import { Card, Table, Tag, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import type { ColumnsType } from 'antd/es/table'
import { useTranslation } from 'react-i18next'
import { listTenants } from '@/api/system'
import PageHeader from '@/components/PageHeader'
import type { TenantRow, TenantStatus } from '@/types/admin'
import { formatBytes, formatDateTime } from '@/utils/format'

const STATUS_COLORS: Record<TenantStatus, string> = { active: 'green', suspended: 'orange', deleted: 'default' }
const STATUS_KEYS: Record<TenantStatus, string> = {
  active: 'platform.statusActive',
  suspended: 'platform.statusSuspended',
  deleted: 'platform.statusDeleted',
}

/** Step B8e: the organisations (BlueID tenants) the platform serves — for the platform's operators only. */
export default function TenantsPage() {
  const { t } = useTranslation()
  const tenants = useQuery({ queryKey: ['platform', 'tenants'], queryFn: listTenants })

  const columns: ColumnsType<TenantRow> = [
    {
      title: t('platform.id'),
      dataIndex: 'id',
      render: (id: string, row) => (
        <>
          <Typography.Text copyable code>
            {id}
          </Typography.Text>
          {row.isPlatform && <Tag color="blue" style={{ marginLeft: 8 }}>{t('platform.platformTenant')}</Tag>}
        </>
      ),
    },
    { title: t('platform.name'), dataIndex: 'name', render: (name: string) => name || '—' },
    {
      title: t('platform.status'),
      dataIndex: 'status',
      render: (status: TenantStatus) => <Tag color={STATUS_COLORS[status]}>{t(STATUS_KEYS[status])}</Tag>,
    },
    {
      title: t('platform.siteName'),
      dataIndex: 'sitesUrl',
      render: (url?: string | null) => (url ? <Typography.Link href={url} target="_blank" rel="noreferrer">{url.replace('https://', '')}</Typography.Link> : '—'),
    },
    { title: t('platform.created'), dataIndex: 'createdAt', render: (v: string) => formatDateTime(v) },
    {
      title: t('platform.provisioned'),
      dataIndex: 'provisionedAt',
      render: (v?: string | null) => (v ? formatDateTime(v) : t('platform.notProvisioned')),
    },
    { title: t('platform.users'), dataIndex: 'activeUsers', align: 'right' },
    { title: t('platform.storage'), dataIndex: 'storageBytes', align: 'right', render: (v: number) => formatBytes(v) },
  ]

  return (
    <>
      <PageHeader title={t('platform.title')} description={t('platform.hint')} />
      <Card size="small">
        <Table<TenantRow> rowKey="id" size="middle" loading={tenants.isLoading} dataSource={tenants.data ?? []} columns={columns} pagination={false} scroll={{ x: true }} />
      </Card>
    </>
  )
}

import { useState } from 'react'
import { Alert, Button, Card, Dropdown, Empty, Progress, Space, Table, Tag, Typography, type MenuProps } from 'antd'
import { MoreOutlined, SafetyCertificateOutlined } from '@ant-design/icons'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import type { ColumnsType } from 'antd/es/table'
import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router-dom'
import { qk } from '@/api/queryKeys'
import { exportUsers, listUsers, setUserRoles } from '@/api/users'
import BlueIdManagedNotice from '@/components/BlueIdManagedNotice'
import ExportButtons from '@/components/ExportButtons'
import PageHeader from '@/components/PageHeader'
import { useCan } from '@/hooks/usePermissions'
import { useServerTable } from '@/hooks/useServerTable'
import type { UserDto, UserFilter, UserStatus } from '@/types/admin'
import { formatBytes, formatDateTime, percentOf } from '@/utils/format'
import { openPrintView } from '@/utils/print'
import RoleAssignModal from '../RoleAssignModal'
import UserFilters from './UserFilters'

const INITIAL_FILTER: UserFilter = {}
const STATUS_COLOR: Record<UserStatus, string> = { active: 'green', locked: 'red', inactive: 'default' }

/** People of the organisation (from the BlueID directory): search/filter, export, BlueDrive roles. Everything else is changed in BlueID. */
export default function UsersPage() {
  const { t } = useTranslation()
  const can = useCan()
  // ?user={id}: one person (BlueAdmin's deep link to a person's BlueDrive settings).
  const [searchParams, setSearchParams] = useSearchParams()
  const onlyUser = searchParams.get('user') ?? undefined
  const table = useServerTable<UserFilter>(onlyUser ? { ...INITIAL_FILTER, userId: onlyUser } : INITIAL_FILTER)
  const { params, onTableChange, pagination, sortOrderOf } = table
  const showAll = () => {
    table.setFilter({ userId: undefined })
    setSearchParams((p) => {
      p.delete('user')
      return p
    })
  }

  const [rolesOf, setRolesOf] = useState<UserDto | null>(null)

  const query = useQuery({
    queryKey: [...qk.users, 'list', params],
    queryFn: () => listUsers(params),
    placeholderData: keepPreviousData,
  })

  const exportFilter = { ...table.filter, sort: params.sort }

  const rowMenu = (): MenuProps['items'] =>
    can('user.edit') ? [{ key: 'roles', icon: <SafetyCertificateOutlined />, label: t('blueId.roles') }] : []

  const onMenu = (u: UserDto, key: string) => {
    if (key === 'roles') setRolesOf(u)
  }

  const columns: ColumnsType<UserDto> = [
    {
      title: t('user.account'),
      key: 'username',
      sorter: true,
      sortOrder: sortOrderOf('username'),
      render: (_, u) => (
        <Space orientation="vertical" size={0}>
          <Typography.Text strong>{u.fullName}</Typography.Text>
          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
            {u.username}
            {u.email ? ` · ${u.email}` : ''}
          </Typography.Text>
        </Space>
      ),
    },
    // Long unit names would otherwise push status, storage and last sign-in out of view.
    { title: t('user.organization'), dataIndex: 'organizationName', width: 220, ellipsis: true, render: (v: string | null) => v || t('common.none') },
    { title: t('user.position'), dataIndex: 'position', width: 160, ellipsis: true },
    {
      title: t('user.roles'),
      dataIndex: 'roles',
      render: (roles: UserDto['roles']) =>
        roles.length ? (
          <Space size={[4, 4]} wrap>
            {roles.map((r) => (
              <Tag key={r.id}>{r.name}</Tag>
            ))}
          </Space>
        ) : (
          <Typography.Text type="secondary">{t('common.none')}</Typography.Text>
        ),
    },
    {
      title: t('common.status'),
      dataIndex: 'status',
      render: (s: UserStatus) => (
        <Space size={4} wrap>
          <Tag color={STATUS_COLOR[s]}>{t(`user.status.${s}`)}</Tag>
        </Space>
      ),
    },
    {
      title: t('user.storage'),
      key: 'usedBytes',
      sorter: true,
      sortDirections: ['descend'],
      sortOrder: sortOrderOf('usedBytes'),
      render: (_, u) => {
        const percent = percentOf(u.usedBytes, u.quotaBytes)
        return (
          <div style={{ minWidth: 140 }}>
            <Progress
              percent={percent}
              size="small"
              showInfo={false}
              status={percent >= 100 ? 'exception' : undefined}
              strokeColor={percent >= 80 && percent < 100 ? '#d48806' : undefined}
            />
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {formatBytes(u.usedBytes)} / {formatBytes(u.quotaBytes)}
            </Typography.Text>
          </div>
        )
      },
    },
    {
      title: t('user.lastLogin'),
      key: 'lastLoginAt',
      dataIndex: 'lastLoginAt',
      sorter: true,
      sortDirections: ['descend'],
      sortOrder: sortOrderOf('lastLoginAt'),
      render: (v: string | null) => formatDateTime(v) || t('user.neverLoggedIn'),
    },
    {
      title: t('common.actions'),
      key: 'actions',
      fixed: 'right',
      width: 64,
      render: (_, u) => {
        const items = rowMenu()
        return items?.length ? (
          <Dropdown menu={{ items, onClick: ({ key }) => onMenu(u, key) }} trigger={['click']}>
            <Button type="text" icon={<MoreOutlined />} aria-label={t('common.actions')} />
          </Dropdown>
        ) : null
      },
    },
  ]

  return (
    <>
      <PageHeader
        title={t('menu.users')}
        description={t('user.pageHint')}
        extra={
          <Space wrap>
            <ExportButtons
              onExport={(format) => exportUsers(exportFilter, format)}
              onPrint={() => openPrintView('/print/users', exportFilter)}
            />
          </Space>
        }
      />
      <Card size="small">
        <BlueIdManagedNotice what="users" />
        <UserFilters table={table} />
        {table.filter.userId && (
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 12 }}
            title={t('user.onlyOnePerson')}
            action={
              <Button size="small" onClick={showAll}>
                {t('user.showAllPeople')}
              </Button>
            }
          />
        )}
        <Table<UserDto>
          rowKey="id"
          size="middle"
          columns={columns}
          dataSource={query.data?.items}
          loading={query.isFetching}
          pagination={pagination(query.data?.total)}
          onChange={onTableChange}
          scroll={{ x: 'max-content' }}
          locale={{ emptyText: <Empty description={t('empty.users')} /> }}
        />
      </Card>

      <RoleAssignModal
        open={rolesOf !== null}
        title={t('blueId.rolesOf', { name: rolesOf?.fullName ?? '' })}
        load={() => Promise.resolve(rolesOf?.roles.map((r) => r.id) ?? [])}
        save={(ids) => (rolesOf ? setUserRoles(rolesOf.id, ids) : Promise.resolve())}
        onClose={(saved) => {
          setRolesOf(null)
          if (saved) void query.refetch()
        }}
      />
    </>
  )
}

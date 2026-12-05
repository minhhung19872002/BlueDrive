import { useState } from 'react'
import { Button, Card, Empty, Input, Space, Table, Tooltip, Typography } from 'antd'
import { SafetyCertificateOutlined, TeamOutlined } from '@ant-design/icons'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import type { ColumnsType } from 'antd/es/table'
import { useTranslation } from 'react-i18next'
import { qk } from '@/api/queryKeys'
import { getUserGroupRoles, listUserGroups, setUserGroupRoles } from '@/api/users'
import BlueIdManagedNotice from '@/components/BlueIdManagedNotice'
import PageHeader from '@/components/PageHeader'
import { useCan } from '@/hooks/usePermissions'
import { useServerTable } from '@/hooks/useServerTable'
import type { UserGroupDto } from '@/types/admin'
import { formatDateTime } from '@/utils/format'
import RoleAssignModal from '../RoleAssignModal'

const INITIAL_FILTER: { q?: string } = {}

/** Groups of the organisation (from the BlueID directory, with their members); BlueDrive decides only the roles of a group. */
export default function UserGroupsPage() {
  const { t } = useTranslation()
  const can = useCan()
  const table = useServerTable(INITIAL_FILTER)
  const [rolesOf, setRolesOf] = useState<UserGroupDto | null>(null)

  const query = useQuery({
    queryKey: [...qk.userGroups, 'list', table.params],
    queryFn: () => listUserGroups(table.params),
    placeholderData: keepPreviousData,
  })

  const columns: ColumnsType<UserGroupDto> = [
    { title: t('group.name'), dataIndex: 'name', render: (v: string) => <Typography.Text strong>{v}</Typography.Text> },
    { title: t('common.description'), dataIndex: 'description', ellipsis: true },
    {
      title: t('group.memberCount'),
      dataIndex: 'memberCount',
      align: 'right',
      render: (v: number) => (
        <Space size={4}>
          <TeamOutlined /> {v}
        </Space>
      ),
    },
    { title: t('common.createdAt'), dataIndex: 'createdAt', render: formatDateTime },
    {
      title: t('common.actions'),
      key: 'actions',
      fixed: 'right',
      width: 96,
      render: (_, g) => (
        <Space size={4}>
          {can('usergroup.edit') && (
            <Tooltip title={t('blueId.roles')}>
              <Button size="small" type="text" icon={<SafetyCertificateOutlined />} aria-label={t('blueId.roles')} onClick={() => setRolesOf(g)} />
            </Tooltip>
          )}
        </Space>
      ),
    },
  ]

  return (
    <>
      <PageHeader
        title={t('menu.userGroups')}
        description={t('group.pageHint')}
      />
      <Card size="small">
        <BlueIdManagedNotice what="groups" />
        <Input.Search
          allowClear
          placeholder={t('group.searchPlaceholder')}
          onSearch={(q) => table.setFilter({ q: q || undefined })}
          style={{ maxWidth: 360, marginBottom: 12 }}
        />
        <Table<UserGroupDto>
          rowKey="id"
          size="middle"
          columns={columns}
          dataSource={query.data?.items}
          loading={query.isFetching}
          pagination={table.pagination(query.data?.total)}
          onChange={table.onTableChange}
          scroll={{ x: 'max-content' }}
          locale={{ emptyText: <Empty description={t('empty.userGroups')} /> }}
        />
      </Card>
      <RoleAssignModal
        open={rolesOf !== null}
        title={t('blueId.rolesOf', { name: rolesOf?.name ?? '' })}
        load={() => (rolesOf ? getUserGroupRoles(rolesOf.id) : Promise.resolve([]))}
        save={(ids) => (rolesOf ? setUserGroupRoles(rolesOf.id, ids) : Promise.resolve())}
        onClose={() => setRolesOf(null)}
      />
    </>
  )
}

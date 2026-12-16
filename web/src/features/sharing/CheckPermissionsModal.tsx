import { useState } from 'react'
import { Alert, Empty, Modal, Skeleton, Space, Table, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { explainPermissions, type PermissionSourceDto, type PrincipalKind } from '@/api/permissions'
import type { PrincipalType } from '@/types/sharing'
import UserPicker from '@/pages/admin/userGroups/UserPicker'
import { formatDateTime } from '@/utils/format'
import PrincipalIcon from './PrincipalIcon'

const ICON: Partial<Record<PrincipalKind, PrincipalType>> = {
  group: 'group',
  org_unit: 'organization',
  org_unit_tree: 'organization',
  everyone: 'organization',
  space_group: 'space',
  role: 'role',
}

/** How a person got a source of access, in the words of SharePoint's "Check permissions". */
function viaKey(s: PermissionSourceDto) {
  if (s.origin === 'space_default') return 'spaceDefault'
  if (s.principalKind === 'user') return s.origin === 'inherited' ? 'inherited' : 'direct'
  return s.principalKind
}

/** "Check permissions" (SP-038): pick a person, see the permission levels they have here and what gives them each one. */
export default function CheckPermissionsModal({ itemId, open, onClose }: { itemId: string; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const [userId, setUserId] = useState<string | null>(null)
  const result = useQuery({
    queryKey: ['explain-permissions', itemId, userId],
    queryFn: () => explainPermissions(itemId, userId!),
    enabled: open && !!userId,
  })
  const data = result.data
  return (
    <Modal open={open} onCancel={onClose} footer={null} title={t('checkPermissions.title')} width={720} destroyOnHidden>
      <Space orientation="vertical" size={12} style={{ width: '100%' }}>
        <Typography.Text type="secondary">{t('checkPermissions.hint')}</Typography.Text>
        <UserPicker single value={userId ? [userId] : []} onChange={(ids) => setUserId(ids[0] ?? null)} />
        {!userId ? null : result.isLoading ? (
          <Skeleton active />
        ) : result.isError ? (
          <Alert type="error" showIcon title={t('checkPermissions.failed')} />
        ) : data ? (
          <>
            {data.sources.length === 0 ? (
              <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('checkPermissions.none')} />
            ) : (
              <Table<PermissionSourceDto>
                rowKey={(s, i) => `${s.principal}-${s.level}-${i}`}
                size="small"
                pagination={false}
                dataSource={data.sources}
                scroll={{ x: 'max-content' }}
                columns={[
                  {
                    title: t('checkPermissions.level'),
                    dataIndex: 'level',
                    width: 200,
                    render: (v: string) => (
                      <Typography.Text strong ellipsis={{ tooltip: v }} style={{ maxWidth: 184 }}>
                        {v}
                      </Typography.Text>
                    ),
                  },
                  {
                    title: t('checkPermissions.givenThrough'),
                    key: 'via',
                    render: (_, s) => (
                      <Space size={6}>
                        <PrincipalIcon type={s.origin === 'space_default' ? 'space' : (ICON[s.principalKind] ?? 'user')} />
                        <span>
                          {t(`checkPermissions.via.${viaKey(s)}`)}
                          {s.principal && s.principalKind !== 'user' ? `: ${s.principal}` : ''}
                        </span>
                      </Space>
                    ),
                  },
                  { title: t('checkPermissions.expires'), dataIndex: 'expiresAt', render: (v: string | null) => (v ? formatDateTime(v) : '—') },
                ]}
              />
            )}
            {data.inherited && <Typography.Text type="secondary">{t('checkPermissions.inheritedFrom', { name: data.scopeName })}</Typography.Text>}
            {data.restrictions.map((r) => (
              <Alert key={r} type="warning" showIcon title={r} />
            ))}
          </>
        ) : null}
      </Space>
    </Modal>
  )
}

import { Button, Skeleton, Space, Tag, Typography } from 'antd'
import SimpleList from '@/components/SimpleList'
import { SafetyOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getErrorMessage } from '@/api/errors'
import { getItemPermissions } from '@/api/permissions'
import PrincipalIcon from '@/features/sharing/PrincipalIcon'

const MAX_SHOWN = 8

/** "Ai có quyền truy cập" block of the info panel: the share dialog's own data, so the two never disagree. */
export default function AccessSummary({
  id,
  onManage,
}: {
  id: string
  onManage?: () => void
}) {
  const { t } = useTranslation()
  const access = useQuery({ queryKey: ['item-permissions', id], queryFn: () => getItemPermissions(id), retry: 0 })
  const entries = (access.data?.entries ?? []).filter((e) => e.principalKind !== 'link')

  return (
    <div>
      <Typography.Title level={5} style={{ marginTop: 16 }}>
        {t('info.whoHasAccess')}
      </Typography.Title>
      {access.isLoading ? (
        <Skeleton active paragraph={{ rows: 2 }} title={false} />
      ) : access.isError ? (
        <Typography.Text type="secondary">{getErrorMessage(access.error)}</Typography.Text>
      ) : (
        <SimpleList
          size="small"
          split={false}
          dataSource={entries.slice(0, MAX_SHOWN)}
          renderItem={(e) => (
            <SimpleList.Item style={{ paddingInline: 0 }}>
              <Space size={6} style={{ minWidth: 0 }}>
                <PrincipalIcon kind={e.principalKind} />
                <Typography.Text ellipsis style={{ maxWidth: 170 }} title={`${e.principalName} · ${e.originLabel}`}>
                  {e.principalName}
                </Typography.Text>
              </Space>
              <Tag style={{ marginInlineEnd: 0 }}>{e.levelName}</Tag>
            </SimpleList.Item>
          )}
          footer={
            entries.length > MAX_SHOWN ? (
              <Typography.Text type="secondary">{t('info.moreAccess', { count: entries.length - MAX_SHOWN })}</Typography.Text>
            ) : undefined
          }
        />
      )}
      {access.data?.generalAccess === 'organization' && (
        <Typography.Text type="secondary">{t('sharing.people.organization')}</Typography.Text>
      )}
      {onManage && (
        <Button block icon={<SafetyOutlined />} onClick={onManage} style={{ marginTop: 8 }}>
          {t('actions.manageAccess')}
        </Button>
      )}
    </div>
  )
}

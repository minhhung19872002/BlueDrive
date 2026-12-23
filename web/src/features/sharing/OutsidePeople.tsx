import { Button, Popconfirm, Space, Tag, Typography } from 'antd'
import { DeleteOutlined, MailOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { listInvitedLinks, removeLinkInvite } from '@/api/sharing'
import SimpleList from '@/components/SimpleList'
import { useApiMutation } from '@/hooks/useApiMutation'
import type { ResourceType } from '@/types/sharing'
import { formatDateTime } from '@/utils/format'

/** People outside the organisation an item was shared with by email (OD-067): they open it with a code, so they are no users to list. */
export default function OutsidePeople({ resourceType, resourceId, canRemove }: { resourceType: ResourceType; resourceId: string; canRemove: boolean }) {
  const { t } = useTranslation()
  const key = ['invited-links', resourceId]
  const links = useQuery({ queryKey: key, queryFn: () => listInvitedLinks(resourceType, resourceId) })
  const remove = useApiMutation((p: { link: string; email: string }) => removeLinkInvite(p.link, p.email), { invalidate: [key] })
  const people = (links.data ?? []).filter((l) => l.status === 'active').flatMap((l) => (l.emails ?? []).map((email) => ({ email, link: l })))
  if (people.length === 0) return null
  return (
    <SimpleList
      size="small"
      dataSource={people}
      renderItem={({ email, link }) => (
        <SimpleList.Item
          key={`${link.id}:${email}`}
          actions={
            canRemove
              ? [
                  <Popconfirm key="del" title={t('sharing.outside.removeConfirm', { email })} okText={t('common.confirm')} cancelText={t('common.cancel')} okButtonProps={{ danger: true }} onConfirm={() => remove.mutate({ link: link.id, email })}>
                    <Button size="small" type="text" danger icon={<DeleteOutlined />} aria-label={t('sharing.outside.remove', { email })} />
                  </Popconfirm>,
                ]
              : []
          }
        >
          <Space wrap size={[8, 0]} style={{ minWidth: 0 }}>
            <MailOutlined />
            <Typography.Text style={{ overflowWrap: 'anywhere' }}>{email}</Typography.Text>
            <Tag>{t('sharing.outside.tag')}</Tag>
            <Typography.Text type="secondary">
              {link.levelName}
              {link.expiresAt && ` · ${t('sharing.expiresOn', { date: formatDateTime(link.expiresAt) })}`}
            </Typography.Text>
          </Space>
        </SimpleList.Item>
      )}
    />
  )
}

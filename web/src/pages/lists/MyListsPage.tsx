import { Button, Empty, Table, Typography } from 'antd'
import { UnorderedListOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { listRecentLists, type RecentList } from '@/api/lists'
import PageHeader from '@/components/PageHeader'
import { formatDateTime } from '@/utils/format'

/** The Lists home (SP-230): every list the person opened lately, whatever the site. */
export default function MyListsPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const lists = useQuery({ queryKey: ['lists', 'recent', 100], queryFn: () => listRecentLists(100) })
  return (
    <>
      <PageHeader title={t('lists.recent.title')} description={t('lists.recent.hint')} />
      <Table<RecentList>
        rowKey="id"
        size="middle"
        loading={lists.isLoading}
        dataSource={lists.data ?? []}
        pagination={false}
        scroll={{ x: 'max-content' }}
        locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('lists.recent.empty')} /> }}
        columns={[
          {
            title: t('lists.recent.name'),
            key: 'title',
            ellipsis: true,
            render: (_, l) => (
              <Button type="link" icon={<UnorderedListOutlined />} style={{ padding: 0, maxWidth: '100%' }} onClick={() => navigate(`/sites/${l.siteAlias}/lists/${l.id}`)}>
                <Typography.Text ellipsis style={{ color: 'inherit' }}>
                  {l.title}
                </Typography.Text>
              </Button>
            ),
          },
          {
            title: t('lists.recent.site'),
            key: 'site',
            ellipsis: true,
            width: 220,
            render: (_, l) => (
              <Button type="link" style={{ padding: 0, maxWidth: '100%' }} onClick={() => navigate(`/sites/${l.siteAlias}`)}>
                <Typography.Text ellipsis style={{ color: 'inherit' }}>
                  {l.siteTitle}
                </Typography.Text>
              </Button>
            ),
          },
          { title: t('lists.recent.items'), key: 'items', width: 100, align: 'right', render: (_, l) => l.itemCount },
          { title: t('lists.recent.visited'), key: 'visited', width: 170, render: (_, l) => formatDateTime(l.visitedAt) },
        ]}
      />
    </>
  )
}

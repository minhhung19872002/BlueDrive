import { Button, Empty, Flex, Table, Typography } from 'antd'
import { UnorderedListOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { FAVORITE_LISTS_KEY, listFavoriteLists, listRecentLists, type RecentList } from '@/api/lists'
import PageHeader from '@/components/PageHeader'
import ListFavoriteButton from '@/features/lists/ListFavoriteButton'
import { formatDateTime } from '@/utils/format'

function ListTable({ rows, loading, empty, showVisited }: { rows: RecentList[]; loading: boolean; empty: string; showVisited: boolean }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  return (
    <Table<RecentList>
      rowKey="id"
      size="middle"
      loading={loading}
      dataSource={rows}
      pagination={false}
      scroll={{ x: 'max-content' }}
      locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={empty} /> }}
      columns={[
        {
          title: t('lists.recent.name'),
          key: 'title',
          ellipsis: true,
          render: (_, l) => (
            <Flex align="center" gap={4} style={{ minWidth: 0 }}>
              <ListFavoriteButton listId={l.id} size="small" />
              <Button type="link" icon={<UnorderedListOutlined />} style={{ padding: 0, maxWidth: '100%', minWidth: 0 }} onClick={() => navigate(`/sites/${l.siteAlias}/lists/${l.id}`)}>
                <Typography.Text ellipsis style={{ color: 'inherit' }}>
                  {l.title}
                </Typography.Text>
              </Button>
            </Flex>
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
        ...(showVisited
          ? [{ title: t('lists.recent.visited'), key: 'visited', width: 170, render: (_: unknown, l: RecentList) => (l.visitedAt ? formatDateTime(l.visitedAt) : '—') }]
          : []),
      ]}
    />
  )
}

/** The Lists home (SP-230): the person's favourite lists and the ones opened lately, whatever the site. */
export default function MyListsPage() {
  const { t } = useTranslation()
  const recent = useQuery({ queryKey: ['lists', 'recent', 100], queryFn: () => listRecentLists(100) })
  const favorites = useQuery({ queryKey: FAVORITE_LISTS_KEY, queryFn: listFavoriteLists, staleTime: 30_000 })
  return (
    <>
      <PageHeader title={t('lists.recent.title')} description={t('lists.recent.hint')} />
      <Typography.Title level={5}>{t('lists.recent.favorites')}</Typography.Title>
      <ListTable rows={favorites.data ?? []} loading={favorites.isLoading} empty={t('lists.recent.favoritesEmpty')} showVisited={false} />
      <Typography.Title level={5} style={{ marginTop: 24 }}>
        {t('lists.recent.recentTitle')}
      </Typography.Title>
      <ListTable rows={recent.data ?? []} loading={recent.isLoading} empty={t('lists.recent.empty')} showVisited />
    </>
  )
}

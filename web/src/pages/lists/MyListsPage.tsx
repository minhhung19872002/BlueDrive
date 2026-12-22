import { useState } from 'react'
import { Button, Empty, Flex, Table, Typography } from 'antd'
import { PlusOutlined, UnorderedListOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { FAVORITE_LISTS_KEY, listFavoriteLists, listPersonalLists, listRecentLists, PERSONAL_LISTS_KEY, type RecentList } from '@/api/lists'
import PageHeader from '@/components/PageHeader'
import CreateListModal from '@/features/lists/CreateListModal'
import DeletedListsButton from '@/features/lists/DeletedListsButton'
import ListFavoriteButton from '@/features/lists/ListFavoriteButton'
import { formatDateTime } from '@/utils/format'

function ListTable({ rows, loading, empty, showVisited = false, showSite = true }: { rows: RecentList[]; loading: boolean; empty: string; showVisited?: boolean; showSite?: boolean }) {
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
        ...(showSite
          ? [
              {
                title: t('lists.recent.site'),
                key: 'site',
                ellipsis: true,
                width: 220,
                render: (_: unknown, l: RecentList) =>
                  l.isPersonal ? (
                    // A personal list has no site to open: the name of the person it belongs to.
                    <Typography.Text ellipsis type="secondary">
                      {l.siteTitle}
                    </Typography.Text>
                  ) : (
                    <Button type="link" style={{ padding: 0, maxWidth: '100%' }} onClick={() => navigate(`/sites/${l.siteAlias}`)}>
                      <Typography.Text ellipsis style={{ color: 'inherit' }}>
                        {l.siteTitle}
                      </Typography.Text>
                    </Button>
                  ),
              },
            ]
          : []),
        { title: t('lists.recent.items'), key: 'items', width: 100, align: 'right', render: (_, l) => l.itemCount },
        ...(showVisited
          ? [{ title: t('lists.recent.visited'), key: 'visited', width: 170, render: (_: unknown, l: RecentList) => (l.visitedAt ? formatDateTime(l.visitedAt) : '—') }]
          : []),
      ]}
    />
  )
}

/** The Lists home (SP-230): the person's favourite lists, their personal ones (SP-231) and the ones opened lately, whatever the site. */
export default function MyListsPage() {
  const { t } = useTranslation()
  const recent = useQuery({ queryKey: ['lists', 'recent', 100], queryFn: () => listRecentLists(100) })
  const favorites = useQuery({ queryKey: FAVORITE_LISTS_KEY, queryFn: listFavoriteLists, staleTime: 30_000 })
  const personal = useQuery({ queryKey: PERSONAL_LISTS_KEY, queryFn: listPersonalLists })
  const [creating, setCreating] = useState(false)
  return (
    <>
      <PageHeader
        title={t('lists.recent.title')}
        description={t('lists.recent.hint')}
        extra={
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>
            {t('lists.create.title')}
          </Button>
        }
      />
      {creating && <CreateListModal onClose={() => setCreating(false)} />}
      <Typography.Title level={5}>{t('lists.recent.favorites')}</Typography.Title>
      <ListTable rows={favorites.data ?? []} loading={favorites.isLoading} empty={t('lists.recent.favoritesEmpty')} />
      <Flex align="center" justify="space-between" gap={8} wrap style={{ margin: '24px 0 8px' }}>
        <Typography.Title level={5} style={{ margin: 0 }}>
          {t('lists.recent.personalTitle')}
        </Typography.Title>
        <DeletedListsButton />
      </Flex>
      <ListTable rows={personal.data ?? []} loading={personal.isLoading} empty={t('lists.recent.personalEmpty')} showSite={false} />
      <Typography.Title level={5} style={{ marginTop: 24 }}>
        {t('lists.recent.recentTitle')}
      </Typography.Title>
      <ListTable rows={recent.data ?? []} loading={recent.isLoading} empty={t('lists.recent.empty')} showVisited />
    </>
  )
}

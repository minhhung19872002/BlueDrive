import { useState } from 'react'
import { Avatar, Card, Col, Empty, Row, Segmented, Space, Tag, Typography } from 'antd'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { listCollaborators, listSharedByMe, listSharedWithMe, type Collaborator } from '@/api/sharing'
import PageHeader from '@/components/PageHeader'
import SimpleList from '@/components/SimpleList'
import { useDriveActions } from '@/features/drive/actions/useDriveActions'
import DriveItemTable from '@/features/drive/lists/DriveItemTable'
import { itemKey } from '@/features/drive/utils'
import { useServerTable } from '@/hooks/useServerTable'

type Direction = 'withMe' | 'byMe'

const initials = (name: string) =>
  name
    .split(/\s+/)
    .filter(Boolean)
    .slice(-2)
    .map((w) => w[0]!.toUpperCase())
    .join('')

/** OD-007 "People": the people you share with, and every item between you and one of them, both ways. */
export default function PeoplePage() {
  const { t } = useTranslation()
  const people = useQuery({ queryKey: ['collaborators'], queryFn: listCollaborators })
  const [picked, setPicked] = useState<string | null>(null)
  const [direction, setDirection] = useState<Direction | null>(null)
  const list = people.data ?? []
  const person: Collaborator | undefined = list.find((p) => p.user.id === picked) ?? list[0]
  const dir: Direction = direction ?? (person && person.sharedWithMe === 0 ? 'byMe' : 'withMe')
  const table = useServerTable<Record<string, never>>({})
  const items = useQuery({
    queryKey: ['person-items', person?.user.id, dir, table.params],
    queryFn: async () => {
      if (dir === 'withMe') {
        const r = await listSharedWithMe({ ...table.params, sharedBy: person!.user.id })
        return { total: r.total, rows: r.items.map((s) => ({ key: itemKey(s.item), item: s.item, at: s.sharedAt })) }
      }
      const r = await listSharedByMe({ ...table.params, with: person!.user.id })
      return { total: r.total, rows: r.items.map((s) => ({ key: itemKey(s.item), item: s.item, at: s.lastSharedAt })) }
    },
    enabled: !!person,
    placeholderData: keepPreviousData,
  })
  const rows = items.data?.rows ?? []
  const actions = useDriveActions({ siblingFileIds: rows.filter((r) => r.item.type === 'file').map((r) => r.item.id) })

  return (
    <>
      <PageHeader title={t('people.title')} description={t('people.description')} />
      {list.length === 0 && !people.isLoading ? (
        <Card>
          <Empty description={t('people.none')} />
        </Card>
      ) : (
        <Row gutter={[16, 16]}>
          <Col xs={24} lg={8}>
            <Card styles={{ body: { padding: 8 } }}>
              <SimpleList
                loading={people.isLoading}
                dataSource={list}
                renderItem={(p) => {
                  const active = p.user.id === person?.user.id
                  return (
                    <button
                      type="button"
                      className={active ? 'bd-person bd-person-active' : 'bd-person'}
                      aria-pressed={active}
                      onClick={() => {
                        setPicked(p.user.id)
                        setDirection(null)
                        table.setFilter({})
                      }}
                    >
                      <Avatar size={36}>{initials(p.user.fullName || p.user.username)}</Avatar>
                      <span className="bd-person-text">
                        <Typography.Text strong ellipsis>
                          {p.user.fullName || p.user.username}
                        </Typography.Text>
                        <Typography.Text type="secondary" ellipsis style={{ fontSize: 12 }}>
                          {t('people.counts', { withMe: p.sharedWithMe, byMe: p.sharedByMe })}
                        </Typography.Text>
                      </span>
                    </button>
                  )
                }}
              />
            </Card>
          </Col>
          <Col xs={24} lg={16}>
            {person && (
              <Card
                title={
                  <Space size={8} wrap>
                    <span>{person.user.fullName || person.user.username}</span>
                    {person.user.organizationName && <Tag>{person.user.organizationName}</Tag>}
                  </Space>
                }
                styles={{ body: { padding: 0 } }}
              >
                <div className="bd-person-filter">
                  <Segmented<Direction>
                    value={dir}
                    onChange={(v) => {
                      setDirection(v)
                      table.setFilter({})
                    }}
                    options={[
                      { value: 'withMe', label: t('people.withMe', { count: person.sharedWithMe }) },
                      { value: 'byMe', label: t('people.byMe', { count: person.sharedByMe }) },
                    ]}
                  />
                </div>
                <DriveItemTable<{ at: string }>
                  rows={rows.map((r) => ({ key: r.key, item: r.item, extra: { at: r.at } }))}
                  loading={items.isFetching}
                  actions={actions}
                  dateColumn={{ title: t('drive.sharedAt'), value: (row) => row.extra?.at ?? null }}
                  pagination={table.pagination(items.data?.total)}
                  onChange={table.onTableChange}
                  empty={<Empty description={t(dir === 'withMe' ? 'people.noneWithMe' : 'people.noneByMe')} style={{ padding: '32px 0' }} />}
                />
              </Card>
            )}
          </Col>
        </Row>
      )}
      {actions.dialogs}
    </>
  )
}

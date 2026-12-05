import { useState } from 'react'
import { Input, Table, Tag } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { listGuests, type Guest } from '@/api/permissions'
import PageHeader from '@/components/PageHeader'
import { formatDateTime } from '@/utils/format'

/** Guests from outside: BlueID guest accounts of the organisation, with what is shared with them (invited and removed in BlueID). */
export default function GuestsPage() {
  const { t } = useTranslation()
  const [query, setQuery] = useState('')
  const list = useQuery({ queryKey: ['admin-guests', query], queryFn: () => listGuests(query) })

  return (
    <>
      <PageHeader title={t('menu.guests')} description={t('guests.description')} />
      <Input.Search allowClear placeholder={t('guests.search')} style={{ maxWidth: 360, marginBottom: 12 }} onSearch={setQuery} />
      <Table<Guest>
        rowKey="id"
        loading={list.isLoading}
        dataSource={list.data ?? []}
        scroll={{ x: 'max-content' }}
        pagination={{ pageSize: 20, hideOnSinglePage: true }}
        columns={[
          { title: t('guests.name'), dataIndex: 'name' },
          { title: t('guests.email'), dataIndex: 'email' },
          { title: t('guests.lastLogin'), dataIndex: 'lastLoginAt', render: (v: string | null) => (v ? formatDateTime(v) : t('guests.never')) },
          { title: t('guests.items'), dataIndex: 'sharedItems' },
          {
            title: t('guests.status'),
            dataIndex: 'isActive',
            render: (v: boolean) => <Tag color={v ? 'green' : 'default'}>{v ? t('guests.active') : t('guests.inactive')}</Tag>,
          },
        ]}
      />
    </>
  )
}

import { useState } from 'react'
import { Button, Modal, Table, Typography } from 'antd'
import { DeleteOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { deletedPersonalLists, deletedSiteLists, listKeys, restoreList, type ListSummary } from '@/api/lists'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatDateTime } from '@/utils/format'

/** The deleted lists of a site, or the caller's own personal ones without `siteId`, each with "Restore". */
export default function DeletedListsButton({ siteId }: { siteId?: string }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [open, setOpen] = useState(false)
  const lists = useQuery({
    queryKey: ['lists', 'deleted', siteId ?? 'personal'],
    queryFn: () => (siteId ? deletedSiteLists(siteId) : deletedPersonalLists()),
    enabled: open,
    staleTime: 0,
  })
  const restore = useApiMutation((id: string) => restoreList(id), {
    successMessage: t('lists.restored'),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: listKeys.all })
      void qc.invalidateQueries({ queryKey: ['sites'] }) // its link in the navigation comes back
    },
  })
  return (
    <>
      <Button icon={<DeleteOutlined />} onClick={() => setOpen(true)}>
        {t('lists.deletedLists.title')}
      </Button>
      <Modal open={open} title={t('lists.deletedLists.title')} footer={null} width={640} onCancel={() => setOpen(false)}>
        <Table<ListSummary>
          rowKey="id"
          size="small"
          loading={lists.isLoading}
          dataSource={lists.data ?? []}
          pagination={{ pageSize: 20, hideOnSinglePage: true }}
          scroll={{ x: 'max-content' }}
          locale={{ emptyText: t('lists.recycle.empty') }}
          columns={[
            { title: t('lists.recent.name'), key: 'title', render: (_, l) => <Typography.Text ellipsis={{ tooltip: l.title }} style={{ maxWidth: 260 }}>{l.title}</Typography.Text> },
            { title: t('lists.recent.items'), dataIndex: 'itemCount', align: 'right', width: 80 },
            { title: t('lists.recycle.at'), dataIndex: 'updatedAt', width: 150, render: (v?: string | null) => (v ? formatDateTime(v) : '—') },
            {
              key: 'restore',
              width: 110,
              render: (_, l) => (
                <Button size="small" loading={restore.isPending && restore.variables === l.id} onClick={() => restore.mutate(l.id)}>
                  {t('pages.restore')}
                </Button>
              ),
            },
          ]}
        />
      </Modal>
    </>
  )
}

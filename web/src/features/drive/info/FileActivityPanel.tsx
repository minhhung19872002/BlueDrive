import { useState } from 'react'
import { Empty, Pagination, Result, Spin, Timeline, Typography } from 'antd'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getErrorMessage } from '@/api/errors'
import { getFileActivity } from '@/api/insights'
import { ACTION_COLORS } from '@/features/workspaces/activityColors'
import { formatDateTime } from '@/utils/format'
import '@/styles/collab.css'

const PAGE_SIZE = 20

/** OneDrive's "Activity" in a file's details (OD-139): who created, edited, renamed, moved, shared or commented on this file, newest first. */
export default function FileActivityPanel({ fileId }: { fileId: string }) {
  const { t } = useTranslation()
  const [page, setPage] = useState(1)
  const activity = useQuery({
    queryKey: ['file-activity', fileId, page],
    queryFn: () => getFileActivity(fileId, page, PAGE_SIZE),
    placeholderData: keepPreviousData,
  })
  if (activity.isError) return <Result status="warning" subTitle={getErrorMessage(activity.error)} />
  const items = activity.data?.items ?? []
  return (
    <Spin spinning={activity.isFetching}>
      {items.length === 0 && !activity.isLoading ? (
        <Empty description={t('collab.activity.fileEmpty')} style={{ padding: '24px 0' }} />
      ) : (
        <Timeline
          className="bd-activity"
          items={items.map((a) => ({
            key: a.id,
            color: ACTION_COLORS[a.action] ?? 'gray',
            children: (
              <div>
                <Typography.Text strong>{a.fullName || t('collab.activity.system')}</Typography.Text>{' '}
                <Typography.Text>{t(`collab.activity.actions.${a.action}`, { defaultValue: a.action }).toLowerCase()}</Typography.Text>{' '}
                {a.resourceName && <Typography.Text italic>{a.resourceName}</Typography.Text>}
                <div>
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {formatDateTime(a.occurredAt)}
                  </Typography.Text>
                </div>
              </div>
            ),
          }))}
        />
      )}
      {(activity.data?.total ?? 0) > PAGE_SIZE && (
        <Pagination size="small" current={page} pageSize={PAGE_SIZE} total={activity.data?.total ?? 0} showSizeChanger={false} onChange={setPage} />
      )}
    </Spin>
  )
}

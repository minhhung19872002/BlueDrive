import { useState } from 'react'
import { Button, Skeleton, Typography } from 'antd'
import { EyeOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getFileViewers } from '@/api/drive'
import SimpleList from '@/components/SimpleList'
import { formatDateTime, formatRelative } from '@/utils/format'

const FIRST = 5

/** OneDrive's "file viewers": who opened the file, newest first. Only rendered for people who may edit it (the API refuses others). */
export default function FileViewersSection({ fileId }: { fileId: string }) {
  const { t } = useTranslation()
  const [all, setAll] = useState(false)
  const viewers = useQuery({ queryKey: ['file-viewers', fileId], queryFn: () => getFileViewers(fileId) })
  if (viewers.isError) return null
  const data = viewers.data
  const list = data ? (all ? data.viewers : data.viewers.slice(0, FIRST)) : []
  return (
    <section aria-labelledby={`viewers-${fileId}`} style={{ marginTop: 16 }} data-testid="file-viewers">
      <Typography.Text strong id={`viewers-${fileId}`}>
        <EyeOutlined aria-hidden /> {t('fileViewers.title')}
      </Typography.Text>
      {!data ? (
        <Skeleton active paragraph={{ rows: 2 }} title={false} />
      ) : !data.shown ? (
        <Typography.Paragraph type="secondary">{t('fileViewers.hidden')}</Typography.Paragraph>
      ) : (
        <>
          <SimpleList
            size="small"
            split={false}
            dataSource={list}
            locale={{ emptyText: t('fileViewers.none') }}
            renderItem={(v) => (
              <div key={v.userId} style={{ display: 'flex', justifyContent: 'space-between', gap: 8, padding: '4px 0' }}>
                <Typography.Text ellipsis>{v.name}</Typography.Text>
                <Typography.Text type="secondary" title={formatDateTime(v.lastOpenedAt)} style={{ flexShrink: 0 }}>
                  {formatRelative(v.lastOpenedAt)}
                </Typography.Text>
              </div>
            )}
          />
          {!all && data.viewers.length > FIRST && (
            <Button type="link" size="small" onClick={() => setAll(true)} style={{ paddingInline: 0 }}>
              {t('fileViewers.more', { count: data.total })}
            </Button>
          )}
          <Typography.Paragraph type="secondary" style={{ fontSize: 12, marginBottom: 0 }}>
            {t('fileViewers.hint')}
          </Typography.Paragraph>
        </>
      )}
    </section>
  )
}

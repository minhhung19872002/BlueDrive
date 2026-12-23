import { Button, Space, Tag } from 'antd'
import { CloseOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '@/api/client'
import { qk } from '@/api/queryKeys'
import { useApiMutation } from '@/hooks/useApiMutation'
import type { FileDetail } from '@/types/drive'

/** What the server recognised in the picture: a label finds the other pictures like it, and whoever may edit takes a wrong one off. */
export default function PictureLabels({ fileId, labels, canEdit }: { fileId: string; labels: NonNullable<FileDetail['pictureLabels']>; canEdit: boolean }) {
  const { t, i18n } = useTranslation()
  const remove = useApiMutation((code: string) => api.delete(`/files/${fileId}/picture-labels/${code}`), { invalidate: [qk.file(fileId)] })
  return (
    <Space wrap size={[4, 4]}>
      {labels.map((l) => {
        const name = i18n.language.startsWith('vi') ? l.vi : l.en
        return (
          <Tag key={l.code} style={{ marginInlineEnd: 0 }}>
            <Link to={`/search?q=${encodeURIComponent(name)}`}>{name}</Link>
            {canEdit && (
              <Button
                type="text"
                size="small"
                icon={<CloseOutlined style={{ fontSize: 10 }} />}
                style={{ width: 18, height: 18, marginInlineStart: 2 }}
                aria-label={t('info.removeLabel', { name })}
                disabled={remove.isPending}
                onClick={() => remove.mutate(l.code)}
              />
            )}
          </Tag>
        )
      })}
    </Space>
  )
}

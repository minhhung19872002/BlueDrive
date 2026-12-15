import { useState } from 'react'
import { Button, Popover, Radio, Space, Tooltip, Typography } from 'antd'
import { BellFilled, BellOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getFolderAlert, setFolderAlert, type FolderAlertFrequency } from '@/api/drive'
import { useApiMutation } from '@/hooks/useApiMutation'

type Choice = 'off' | FolderAlertFrequency

/** SharePoint's "Notify me" for a folder or library (SP-182): changes by others, at once or as a daily summary (app + email). */
export default function FolderAlertButton({ workspaceId, folderId }: { workspaceId: string; folderId: string | null }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [open, setOpen] = useState(false)
  const key = ['folder-alert', workspaceId, folderId]
  const alert = useQuery({ queryKey: key, queryFn: () => getFolderAlert(workspaceId, folderId) })
  const save = useApiMutation((choice: Choice) => setFolderAlert(workspaceId, folderId, choice === 'off' ? null : choice), {
    successMessage: (r) => (r.on ? t('drive.alert.saved') : t('drive.alert.stopped')),
    onSuccess: (r) => qc.setQueryData(key, r),
  })
  const on = !!alert.data?.on
  const value: Choice = on ? (alert.data?.frequency ?? 'immediate') : 'off'

  return (
    <Popover
      open={open}
      onOpenChange={setOpen}
      trigger="click"
      placement="bottomRight"
      title={t('drive.alert.title')}
      content={
        <Space orientation="vertical" size={8} style={{ maxWidth: 280 }}>
          <Typography.Text type="secondary" style={{ fontSize: 12 }}>{t('drive.alert.hint')}</Typography.Text>
          <Radio.Group
            value={value}
            disabled={!alert.isSuccess || save.isPending}
            onChange={(e) => save.mutate(e.target.value as Choice)}
            options={[
              { value: 'off', label: t('drive.alert.off') },
              { value: 'immediate', label: t('drive.alert.immediate') },
              { value: 'daily', label: t('drive.alert.daily') },
            ]}
            style={{ display: 'flex', flexDirection: 'column', gap: 4 }}
          />
        </Space>
      }
    >
      <Tooltip title={t('drive.alert.title')}>
        <Button
          icon={on ? <BellFilled /> : <BellOutlined />}
          type={on ? 'primary' : 'default'}
          ghost={on}
          aria-label={t('drive.alert.title')}
          aria-pressed={on}
          disabled={alert.isError}
        />
      </Tooltip>
    </Popover>
  )
}

import { Button, Tooltip } from 'antd'
import { PushpinFilled, PushpinOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { listQuickAccess, QUICK_ACCESS_KEY, setQuickAccess } from '@/api/drive'
import { useApiMutation } from '@/hooks/useApiMutation'

/** OneDrive's "Pin to Quick access" (OD-167): keeps a group at hand in the side menu. */
export default function QuickAccessButton({ workspaceId }: { workspaceId: string }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const places = useQuery({ queryKey: QUICK_ACCESS_KEY, queryFn: listQuickAccess, staleTime: 60_000 })
  const pinned = !!places.data?.some((p) => p.workspaceId === workspaceId)
  const toggle = useApiMutation((pin: boolean) => setQuickAccess(workspaceId, pin), {
    successMessage: (_, pin) => (pin ? t('drive.quickAccess.pinned') : t('drive.quickAccess.unpinned')),
    onSuccess: () => qc.invalidateQueries({ queryKey: QUICK_ACCESS_KEY }),
  })
  const label = pinned ? t('drive.quickAccess.unpin') : t('drive.quickAccess.pin')
  return (
    <Tooltip title={label}>
      <Button
        type="text"
        icon={pinned ? <PushpinFilled /> : <PushpinOutlined />}
        aria-label={label}
        aria-pressed={pinned}
        disabled={!places.isSuccess}
        loading={toggle.isPending}
        onClick={() => toggle.mutate(!pinned)}
      />
    </Tooltip>
  )
}

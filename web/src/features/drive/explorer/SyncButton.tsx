import { Button, Tooltip } from 'antd'
import { CloudSyncOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getDesktopReleases, opensSyncLinks } from '@/api/desktopReleases'
import { useAuthStore } from '@/stores/auth'
import { getMessage } from '@/utils/antdStatic'

const isPhone = /Android|iPhone|iPad|Mobile/i.test(navigator.userAgent)

/** OneDrive's "Sync" (OD-106): opens this library or folder in the BlueDrive folder of the computer (SyncLink of the desktop app). */
export default function SyncButton({ workspaceId, folderId }: { workspaceId: string; folderId: string | null }) {
  const { t } = useTranslation()
  const webOnly = useAuthStore((s) => s.user?.webOnlyDevice)
  const allowed = !isPhone && !webOnly
  const releases = useQuery({ queryKey: ['desktop-releases'], queryFn: getDesktopReleases, staleTime: 60 * 60_000, retry: false, enabled: allowed })
  if (!allowed || !Object.values(releases.data?.channels ?? {}).some((c) => opensSyncLinks(c.version))) return null

  return (
    <Tooltip title={t('drive.sync.hint')}>
      <Button
        icon={<CloudSyncOutlined />}
        aria-label={t('drive.sync.button')}
        onClick={() => {
          // The browser cannot tell whether the app is there: the message says what to do.
          void getMessage().info(t('drive.sync.opening'), 8)
          window.location.href = `bluedrive-desktop://sync/${workspaceId}${folderId ? `/${folderId}` : ''}`
        }}
      />
    </Tooltip>
  )
}

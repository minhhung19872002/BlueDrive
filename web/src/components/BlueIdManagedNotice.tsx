import { Alert, Button } from 'antd'
import { ExportOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { blueIdDirectoryUrl } from '@/api/identity'

/**
 * People (docs/chuyen-sang-blueid.md, step B3): people, groups and units come from the BlueID directory. The admin screens show them
 * and their BlueDrive roles; everything else is changed in BlueID.
 */
export default function BlueIdManagedNotice({ what }: { what: 'users' | 'groups' | 'units' }) {
  const { t } = useTranslation()
  const url = blueIdDirectoryUrl()
  return (
    <Alert
      type="info"
      showIcon
      style={{ marginBottom: 12 }}
      message={t(what === 'users' ? 'blueId.managedUsers' : what === 'groups' ? 'blueId.managedGroups' : 'blueId.managedUnits')}
      action={
        url ? (
          <Button size="small" icon={<ExportOutlined />} href={url} target="_blank" rel="noopener noreferrer">
            {t('blueId.openPortal')}
          </Button>
        ) : undefined
      }
    />
  )
}

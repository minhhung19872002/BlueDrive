import { Button, Result } from 'antd'
import { useTranslation } from 'react-i18next'
import { driveUrl } from '@/api/identity'

/** No organisation has this BlueSite address. The same words for a name never used and one given up. */
export default function UnknownAddressPage() {
  const { t } = useTranslation()
  return (
    <Result
      status="404"
      title={t('siteApp.unknownTitle')}
      subTitle={t('siteApp.unknownDescription')}
      extra={
        <Button type="primary" href={driveUrl()}>
          {t('siteApp.toDrive')}
        </Button>
      }
    />
  )
}

import { useState } from 'react'
import { Alert, Drawer, Space, Spin } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { pageAnalytics, type AnalyticsDays } from '@/api/analytics'
import { TotalsRow, TrendChart } from './AnalyticsCharts'
import { DaysPicker } from './SiteAnalyticsScreen'

/** Page analytics (spec 6.2.11): views, unique viewers, average reading time, daily trend, devices. */
export default function PageAnalyticsDrawer({ pageId, open, onClose }: { pageId: string; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const [days, setDays] = useState<AnalyticsDays>(30)
  const data = useQuery({ queryKey: ['page-analytics', pageId, days], queryFn: () => pageAnalytics(pageId, days), enabled: open })
  return (
    <Drawer open={open} onClose={onClose} title={t('analytics.pageTitle')} width={720} extra={<DaysPicker value={days} onChange={setDays} />}>
      {data.isLoading && <Spin />}
      {data.isError && <Alert type="error" showIcon message={t('analytics.failed')} />}
      {data.data && (
        <Space direction="vertical" style={{ width: '100%' }} size="middle">
          {!data.data.viewersTracked && <Alert type="info" showIcon message={t('analytics.countsOnly')} />}
          <TotalsRow totals={data.data.totals} viewersTracked={data.data.viewersTracked} />
          <TrendChart trend={data.data.trend} />
        </Space>
      )}
    </Drawer>
  )
}

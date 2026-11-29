import { useState } from 'react'
import { Alert, Col, Row, Segmented, Space, Spin, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { siteAnalytics, type AnalyticsDays } from '@/api/analytics'
import type { Site } from '@/api/sites'
import { HoursGrid, PopularList, TotalsRow, TrendChart } from './AnalyticsCharts'

export function DaysPicker({ value, onChange }: { value: AnalyticsDays; onChange: (d: AnalyticsDays) => void }) {
  const { t } = useTranslation()
  return (
    <Segmented
      value={value}
      onChange={(v) => onChange(v as AnalyticsDays)}
      options={[7, 30, 90].map((d) => ({ value: d, label: t('analytics.lastDays', { count: d }) }))}
    />
  )
}

/** Site usage (spec 6.9): views, unique viewers, reading time, devices, trend, hours, popular pages, news and files. */
export default function SiteAnalyticsScreen({ site }: { site: Site }) {
  const { t } = useTranslation()
  const [days, setDays] = useState<AnalyticsDays>(30)
  const data = useQuery({ queryKey: ['site-analytics', site.id, days], queryFn: () => siteAnalytics(site.id, days) })
  return (
    <Space direction="vertical" style={{ width: '100%' }} size="middle">
      <Space wrap style={{ justifyContent: 'space-between', width: '100%' }}>
        <Typography.Title level={3} style={{ margin: 0 }}>{t('analytics.siteTitle')}</Typography.Title>
        <DaysPicker value={days} onChange={setDays} />
      </Space>
      {data.isError && <Alert type="error" showIcon message={t('analytics.failed')} />}
      {data.isLoading && <Spin />}
      {data.data && (
        <>
          {!data.data.viewersTracked && <Alert type="info" showIcon message={t('analytics.countsOnly')} />}
          <TotalsRow totals={data.data.totals} viewersTracked={data.data.viewersTracked} />
          <TrendChart trend={data.data.trend} />
          <HoursGrid hours={data.data.hours} timeZone={data.data.timeZone} />
          <Row gutter={[16, 16]}>
            <Col xs={24} lg={8}><PopularList title={t('analytics.topPages')} items={data.data.topPages} /></Col>
            <Col xs={24} lg={8}><PopularList title={t('analytics.topNews')} items={data.data.topNews} /></Col>
            <Col xs={24} lg={8}><PopularList title={t('analytics.topFiles')} items={data.data.topFiles} /></Col>
          </Row>
          <Typography.Text type="secondary">{t('analytics.dailyNote')}</Typography.Text>
        </>
      )}
    </Space>
  )
}

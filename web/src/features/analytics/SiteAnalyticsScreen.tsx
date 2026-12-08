import { useState } from 'react'
import { Alert, Card, Col, Row, Segmented, Space, Spin, Table, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { siteAnalytics, type AnalyticsDays, type SharedExternallyItem } from '@/api/analytics'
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

/** S-901 "Shared with external users": for who manages the site's permissions. */
function SharedExternally({ items }: { items: SharedExternallyItem[] }) {
  const { t } = useTranslation()
  return (
    <Card title={t('analytics.sharedExternally')} size="small">
      <Typography.Paragraph type="secondary">{t('analytics.sharedExternallyHint')}</Typography.Paragraph>
      <Table<SharedExternallyItem>
        rowKey="id"
        size="small"
        pagination={false}
        dataSource={items}
        locale={{ emptyText: t('analytics.sharedNone') }}
        columns={[
          { title: t('analytics.item'), dataIndex: 'name', render: (name: string, r) => (r.url ? <Link to={r.url}>{name}</Link> : name) },
          { title: t('analytics.anyoneLinks'), dataIndex: 'anyoneLinks', align: 'right' },
          { title: t('analytics.guests'), dataIndex: 'guests', align: 'right' },
        ]}
      />
    </Card>
  )
}

/** Site usage (spec 6.9): views, unique viewers, reading time, devices, trend, hours, popular pages, news and files. */
export default function SiteAnalyticsScreen({ site }: { site: Site }) {
  const { t } = useTranslation()
  const [days, setDays] = useState<AnalyticsDays>(30)
  const data = useQuery({ queryKey: ['site-analytics', site.id, days], queryFn: () => siteAnalytics(site.id, days) })
  return (
    <Space orientation="vertical" style={{ width: '100%' }} size="middle">
      <Space wrap style={{ justifyContent: 'space-between', width: '100%' }}>
        <Typography.Title level={3} style={{ margin: 0 }}>{t('analytics.siteTitle')}</Typography.Title>
        <DaysPicker value={days} onChange={setDays} />
      </Space>
      {data.isError && <Alert type="error" showIcon title={t('analytics.failed')} />}
      {data.isLoading && <Spin />}
      {data.data && (
        <>
          {!data.data.viewersTracked && <Alert type="info" showIcon title={t('analytics.countsOnly')} />}
          <TotalsRow totals={data.data.totals} viewersTracked={data.data.viewersTracked} />
          <TrendChart trend={data.data.trend} />
          <HoursGrid hours={data.data.hours} timeZone={data.data.timeZone} />
          <Row gutter={[16, 16]}>
            <Col xs={24} lg={8}><PopularList title={t('analytics.topPages')} items={data.data.topPages} /></Col>
            <Col xs={24} lg={8}><PopularList title={t('analytics.topNews')} items={data.data.topNews} /></Col>
            <Col xs={24} lg={8}><PopularList title={t('analytics.topFiles')} items={data.data.topFiles} /></Col>
          </Row>
          {data.data.sharedExternally && <SharedExternally items={data.data.sharedExternally} />}
          <Typography.Text type="secondary">{t('analytics.dailyNote')}</Typography.Text>
        </>
      )}
    </Space>
  )
}

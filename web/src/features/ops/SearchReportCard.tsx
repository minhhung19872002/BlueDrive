import { useState } from 'react'
import { Card, Col, Empty, Row, Segmented, Statistic, Table, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getSearchReport, type SearchQueryStat } from '@/api/dashboards'

/** Microsoft Search's usage report (SP-263): the words searched most, and those that found nothing — content to add, or a bookmark to make. */
export default function SearchReportCard() {
  const { t } = useTranslation()
  const [days, setDays] = useState(30)
  const report = useQuery({ queryKey: ['dashboards', 'search-report', days], queryFn: () => getSearchReport(days) })
  const r = report.data
  const table = (rows: SearchQueryStat[], withAverage: boolean) =>
    rows.length === 0 ? (
      <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('dash.search.empty')} />
    ) : (
      <Table<SearchQueryStat>
        size="small"
        rowKey="query"
        pagination={false}
        dataSource={rows}
        scroll={{ x: 'max-content' }}
        columns={[
          { key: 'query', title: t('dash.search.query'), dataIndex: 'query', ellipsis: true, render: (q: string) => <Typography.Text title={q}>{q}</Typography.Text> },
          { key: 'count', title: t('dash.search.count'), dataIndex: 'count', align: 'right', width: 90 },
          ...(withAverage ? [{ key: 'avg', title: t('dash.search.average'), dataIndex: 'averageResults', align: 'right' as const, width: 120 }] : []),
        ]}
      />
    )
  return (
    <Card
      size="small"
      title={t('dash.search.title')}
      loading={report.isLoading}
      extra={
        <Segmented
          size="small"
          value={days}
          onChange={(v) => setDays(Number(v))}
          options={[7, 30, 90].map((d) => ({ value: d, label: t('dash.search.days', { count: d }) }))}
          aria-label={t('dash.search.period')}
        />
      }
    >
      {r && (
        <>
          <Row gutter={[16, 16]} style={{ marginBottom: 16 }}>
            <Col xs={12} md={6}><Statistic title={t('dash.search.searches')} value={r.searches} /></Col>
            <Col xs={12} md={6}><Statistic title={t('dash.search.distinct')} value={r.distinctQueries} /></Col>
            <Col xs={12} md={6}><Statistic title={t('dash.search.withoutResults')} value={r.searches ? Math.round((r.withoutResults / r.searches) * 100) : 0} suffix="%" /></Col>
            <Col xs={12} md={6}>
              <Statistic title={t('dash.search.sites')} value={r.byScope.sites ?? 0} suffix={`/ ${r.searches}`} />
            </Col>
          </Row>
          <Row gutter={[16, 16]}>
            <Col xs={24} lg={12}>
              <Typography.Title level={5}>{t('dash.search.top')}</Typography.Title>
              {table(r.top, true)}
            </Col>
            <Col xs={24} lg={12}>
              <Typography.Title level={5}>{t('dash.search.noResults')}</Typography.Title>
              {table(r.noResults, false)}
            </Col>
          </Row>
          <Typography.Paragraph type="secondary" style={{ marginTop: 12, marginBottom: 0, fontSize: 12 }}>
            {t('dash.search.privacy')}
          </Typography.Paragraph>
        </>
      )}
    </Card>
  )
}

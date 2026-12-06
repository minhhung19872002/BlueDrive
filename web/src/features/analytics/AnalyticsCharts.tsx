import type { TFunction } from 'i18next'
import { Card, Col, Empty, Row, Statistic, Tooltip, Typography } from 'antd'
import SimpleList from '@/components/SimpleList'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip as ChartTooltip, XAxis, YAxis } from 'recharts'
import dayjs from 'dayjs'
import type { PopularItem, UsageDay, UsageHour, UsageTotals } from '@/api/analytics'

function formatSeconds(s: number | null, t: TFunction) {
  if (s === null) return '—'
  return s < 60 ? t('analytics.seconds', { count: Math.round(s) }) : t('analytics.minutes', { m: Math.floor(s / 60), s: Math.round(s % 60) })
}

export function TotalsRow({ totals, viewersTracked }: { totals: UsageTotals; viewersTracked: boolean }) {
  const { t } = useTranslation()
  const mobileShare = totals.views ? Math.round((totals.mobileViews * 100) / totals.views) : 0
  return (
    <Row gutter={[16, 16]}>
      <Col xs={12} md={6}>
        <Card size="small"><Statistic title={t('analytics.views')} value={totals.views} /></Card>
      </Col>
      <Col xs={12} md={6}>
        <Card size="small">
          <Tooltip title={viewersTracked ? undefined : t('analytics.countsOnly')}>
            <Statistic title={t('analytics.uniqueViewers')} value={totals.uniqueViewers ?? '—'} />
          </Tooltip>
        </Card>
      </Col>
      <Col xs={12} md={6}>
        <Card size="small"><Statistic title={t('analytics.readTime')} value={formatSeconds(totals.averageReadSeconds, t)} /></Card>
      </Col>
      <Col xs={12} md={6}>
        <Card size="small">
          <Statistic title={t('analytics.devices')} value={`${100 - mobileShare}% / ${mobileShare}%`} />
          <Typography.Text type="secondary">{t('analytics.desktopMobile')}</Typography.Text>
        </Card>
      </Col>
    </Row>
  )
}

export function TrendChart({ trend }: { trend: UsageDay[] }) {
  const { t } = useTranslation()
  const data = trend.map((d) => ({ day: dayjs(d.day).format('DD/MM'), views: d.views, viewers: d.uniqueViewers ?? 0 }))
  return (
    <Card size="small" title={t('analytics.trend')}>
      <div style={{ width: '100%', height: 240 }} role="img" aria-label={t('analytics.trend')}>
        <ResponsiveContainer>
          <BarChart data={data} margin={{ top: 8, right: 8, bottom: 0, left: -16 }}>
            <CartesianGrid strokeDasharray="3 3" vertical={false} />
            <XAxis dataKey="day" fontSize={11} interval="preserveStartEnd" />
            <YAxis allowDecimals={false} fontSize={11} />
            <ChartTooltip />
            <Bar dataKey="views" name={t('analytics.views')} fill="#1677ff" radius={[3, 3, 0, 0]} />
          </BarChart>
        </ResponsiveContainer>
      </div>
    </Card>
  )
}

/** Traffic by weekday and hour (site time zone): a heat grid, darker = more views. */
export function HoursGrid({ hours, timeZone }: { hours: UsageHour[]; timeZone: string }) {
  const { t } = useTranslation()
  const max = Math.max(1, ...hours.map((h) => h.views))
  const at = new Map(hours.map((h) => [`${h.weekday}:${h.hour}`, h.views]))
  const weekdays = [1, 2, 3, 4, 5, 6, 0]
  return (
    <Card size="small" title={t('analytics.byHour')} extra={<Typography.Text type="secondary">{timeZone}</Typography.Text>}>
      <div className="bs-heat" role="table" aria-label={t('analytics.byHour')}>
        {weekdays.map((d) => (
          <div className="bs-heat-row" role="row" key={d}>
            <span className="bs-heat-label" role="rowheader">{t(`analytics.weekdays.${d}`)}</span>
            {Array.from({ length: 24 }, (_, h) => {
              const v = at.get(`${d}:${h}`) ?? 0
              return (
                <Tooltip key={h} title={`${t(`analytics.weekdays.${d}`)} ${h}:00 — ${v}`}>
                  <span role="cell" className="bs-heat-cell" style={{ opacity: v ? 0.15 + (0.85 * v) / max : 0.05 }} aria-label={`${h}:00 ${v}`} />
                </Tooltip>
              )
            })}
          </div>
        ))}
        <div className="bs-heat-row bs-heat-axis">
          <span className="bs-heat-label" />
          {Array.from({ length: 24 }, (_, h) => <span key={h} className="bs-heat-hour">{h % 6 === 0 ? h : ''}</span>)}
        </div>
      </div>
    </Card>
  )
}

export function PopularList({ title, items }: { title: string; items: PopularItem[] }) {
  const { t } = useTranslation()
  return (
    <Card size="small" title={title}>
      {items.length === 0 ? (
        <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('analytics.noData')} />
      ) : (
        <SimpleList
          size="small"
          dataSource={items}
          renderItem={(i) => (
            <SimpleList.Item extra={<Typography.Text strong>{i.views}</Typography.Text>}>
              <Link to={i.url}>{i.title}</Link>
              {i.uniqueViewers !== null && <Typography.Text type="secondary"> · {t('analytics.viewersCount', { count: i.uniqueViewers })}</Typography.Text>}
            </SimpleList.Item>
          )}
        />
      )}
    </Card>
  )
}

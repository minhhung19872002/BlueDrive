import { lazy, Suspense, useEffect, useState } from 'react'
import { Avatar, Button, Card, Carousel, Empty, Skeleton, Space, Statistic, Tag, Typography } from 'antd'
import SimpleList from '@/components/SimpleList'
import { CalendarOutlined, EnvironmentOutlined, LinkOutlined, PlusOutlined, UserOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import dayjs from 'dayjs'
import { downloadIcs, getNews, getPeople, highlighted, listEvents, listHubEvents, listStats, orgChart, registerEvent, siteActivity, type NewsItem, type PersonCard } from '@/api/news'
import { listSavedForLater } from '@/api/pages'
import { listSites } from '@/api/sites'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatDateTime } from '@/utils/format'
import { useFileUrl, useWebPartEnv } from './context'

type Props = Record<string, unknown>
const str = (v: unknown) => (typeof v === 'string' ? v : '')
const num = (v: unknown, d: number) => (typeof v === 'number' ? v : d)
const ids = (v: unknown) => (Array.isArray(v) ? (v.filter((x) => typeof x === 'string') as string[]) : [])

function Thumb({ fileId, height = 140 }: { fileId?: string | null; height?: number }) {
  const url = useFileUrl(fileId ?? undefined)
  return url ? <img src={url} alt="" className="bs-news-thumb" style={{ height }} /> : <div className="bs-news-thumb bs-news-thumb-empty" style={{ height }} aria-hidden />
}

/** A link to the news item. `duplicate`: a second link to the same place (the thumbnail next to the title) — kept for the mouse, left out of
 *  the tab order and the accessibility tree so keyboard and screen reader users meet one named link per item (WCAG 2.4.4). */
function NewsLink({ n, children, duplicate }: { n: NewsItem; children: React.ReactNode; duplicate?: boolean }) {
  const hidden = duplicate ? { tabIndex: -1, 'aria-hidden': true } : {}
  return n.isLink && n.linkUrl
    ? <a href={n.linkUrl} target="_blank" rel="noopener noreferrer" {...hidden}>{children}</a>
    : <Link to={`/sites/${n.siteAlias}/pages/${n.pageId}`} {...hidden}>{children}</Link>
}

function NewsMeta({ n }: { n: NewsItem }) {
  const { t } = useTranslation()
  return (
    <Space size={6} wrap className="bs-news-meta">
      {n.boosted && <Tag color="gold">{t('news.boosted')}</Tag>}
      {n.orgNews && <Tag color="blue">{t('news.orgNews')}</Tag>}
      <Typography.Text type="secondary">{n.siteTitle}</Typography.Text>
      {n.publishedAt && <Typography.Text type="secondary">· {dayjs(n.publishedAt).format('L')}</Typography.Text>}
      {n.authorName && <Typography.Text type="secondary">· {n.authorName}</Typography.Text>}
    </Space>
  )
}

/** News web part (spec 6.5.3): source, layout, count; only published news the reader may open (trimmed by the server). */
export function NewsView({ props }: { props: Props }) {
  const { site, editing } = useWebPartEnv()
  const { t } = useTranslation()
  const source = str(props.source) || 'site'
  const hubId = hubOf(site)
  const siteIds = source === 'site' ? [site.id] : source === 'hub' ? (hubId ? [hubId] : []) : ids(props.siteIds)
  const count = num(props.count, 4)
  const layout = str(props.layout) || 'topStory'
  const filters = {
    authorId: str(props.authorId) || undefined, pinnedIds: ids(props.pinnedIds), search: str(props.search) || undefined, withinDays: num(props.withinDays, 0) || undefined,
    // Up to three page property conditions, all at once (SharePoint's page property filters).
    properties: ['', '2', '3'].filter((n) => str(props[`propertyKey${n}`])).map((n) => ({ key: str(props[`propertyKey${n}`]), value: str(props[`propertyValue${n}`]) })),
  }
  const q = useQuery({
    queryKey: ['news', source, siteIds, count, filters],
    queryFn: () => getNews({ source, siteIds, take: count, ...filters }),
    enabled: source !== 'hub' || !!hubId })
  const items = q.data ?? []
  const header = (
    <Space style={{ justifyContent: 'space-between', width: '100%' }}>
      <Typography.Title level={4} style={{ margin: 0 }}>{str(props.title) || t('pages.webParts.news')}</Typography.Title>
      <Space>
        {props.showAddNews === true && site.rights.editPages && !editing && <Link to={`/sites/${site.alias}/news/new`}><Button size="small" icon={<PlusOutlined />}>{t('news.add')}</Button></Link>}
        <Link to={`/sites/${site.alias}/news`}>{t('pages.seeAll')}</Link>
      </Space>
    </Space>
  )
  if (!q.isLoading && items.length === 0) return <div>{header}<Empty description={t('news.empty')} /></div>
  const card = (n: NewsItem, big = false) => (
    <article key={n.pageId} className={`bs-news-card ${big ? 'bs-news-big' : ''}`}>
      <NewsLink n={n} duplicate><Thumb fileId={n.thumbnailFileId} height={big ? 260 : 140} /></NewsLink>
      {n.topicHeader && <span className="bs-topic">{n.topicHeader}</span>}
      <NewsLink n={n}><Typography.Title level={big ? 3 : 5} style={{ margin: '6px 0' }}>{n.title}{n.isLink && <LinkOutlined style={{ marginInlineStart: 6, fontSize: 14 }} />}</Typography.Title></NewsLink>
      {n.description && <Typography.Paragraph type="secondary" ellipsis={{ rows: big ? 3 : 2 }} style={{ marginBottom: 4 }}>{n.description}</Typography.Paragraph>}
      <NewsMeta n={n} />
    </article>
  )
  return (
    <div className="bs-news">
      {header}
      {layout === 'topStory' && items.length > 0 && (
        <div className="bs-news-top">
          {card(items[0], true)}
          <div className="bs-news-side">{items.slice(1).map((n) => card(n))}</div>
        </div>
      )}
      {layout === 'list' && (
        <SimpleList dataSource={items} renderItem={(n) => (
          <SimpleList.Item extra={<div style={{ width: 120 }}><Thumb fileId={n.thumbnailFileId} height={80} /></div>}>
            <SimpleList.Item.Meta title={<NewsLink n={n}>{n.title}</NewsLink>} description={<><div>{n.description}</div><NewsMeta n={n} /></>} />
          </SimpleList.Item>
        )} />
      )}
      {(layout === 'sideBySide' || layout === 'tiles') && <div className={layout === 'tiles' ? 'bs-news-tiles' : 'bs-news-side-by-side'}>{items.map((n) => card(n))}</div>}
      {layout === 'carousel' && items.length > 0 && <Carousel autoplay arrows dots>{items.map((n) => <div key={n.pageId}>{card(n, true)}</div>)}</Carousel>}
      {/* Filmstrip: one row scrolled sideways; focusable so the keyboard scrolls it too (WCAG 2.1.1). */}
      {layout === 'filmstrip' && (
        <div className="bs-news-filmstrip" role="region" aria-label={str(props.title) || t('pages.webParts.news')} tabIndex={0}>{items.map((n) => card(n))}</div>
      )}
    </div>
  )
}

/** Highlighted content (spec 6.5.5): a dynamic query over pages, news, files, videos, list items — trimmed in SQL. */
export function HighlightedContentView({ props }: { props: Props }) {
  const { site } = useWebPartEnv()
  const { t } = useTranslation()
  const scope = (str(props.scope) || 'site') as 'site' | 'all'
  const kinds = (Array.isArray(props.kinds) ? props.kinds : ['page']) as string[]
  const body = { scope, siteId: site.id, kinds, sort: str(props.sort) || 'modified', take: num(props.count, 6), withinDays: num(props.withinDays, 0) || undefined, search: str(props.search) || undefined }
  const q = useQuery({ queryKey: ['highlighted', body], queryFn: () => highlighted(body) })
  const layout = str(props.layout) || 'cards'
  // Up to 200 items (like SharePoint): a dozen at a time, "Show more" for the next (the carousel shows them all).
  const [shown, setShown] = useState(HIGHLIGHTED_STEP)
  const all = q.data ?? []
  const items = layout === 'carousel' ? all : all.slice(0, shown)
  const link = (i: (typeof items)[number], text: React.ReactNode) => <Link to={i.url}>{text}</Link>
  return (
    <div>
      <Typography.Title level={4}>{str(props.title) || t('pages.webParts.highlightedContent')}</Typography.Title>
      {!q.isLoading && items.length === 0 && <Empty description={t('news.nothing')} />}
      {layout === 'list' ? (
        <SimpleList dataSource={items} renderItem={(i) => (
          <SimpleList.Item><SimpleList.Item.Meta title={link(i, i.title)} description={<Space size={6}><Tag>{t(`news.kinds.${i.kind}`)}</Tag>{formatDateTime(i.modifiedAt)}</Space>} /></SimpleList.Item>
        )} />
      ) : layout === 'carousel' ? (
        <Carousel arrows dots>{items.map((i) => <div key={i.id}><Card size="small" cover={<Thumb fileId={i.thumbnailFileId} height={200} />}><Card.Meta title={link(i, i.title)} description={t(`news.kinds.${i.kind}`)} /></Card></div>)}</Carousel>
      ) : (
        <div className="bs-news-tiles">
          {items.map((i) => (
            <Card key={i.id} size="small" cover={<Thumb fileId={i.thumbnailFileId} height={120} />}>
              <Card.Meta title={link(i, i.title)} description={<Space size={6} wrap><Tag>{t(`news.kinds.${i.kind}`)}</Tag><Typography.Text type="secondary">{dayjs(i.modifiedAt).format('L')}</Typography.Text>
                {i.views != null && <Typography.Text type="secondary">{t('pages.views', { count: i.views })}</Typography.Text>}</Space>} />
            </Card>
          ))}
        </div>
      )}
      {items.length < all.length && (
        <Button type="link" onClick={() => setShown((n) => n + HIGHLIGHTED_STEP)}>{t('news.showMore', { count: all.length - items.length })}</Button>
      )}
    </div>
  )
}

const HIGHLIGHTED_STEP = 12

// recharts only loads for a page with a chart.
const StatsChart = lazy(() => import('./StatsChart'))

/** The hub a site's page rolls up: the site itself when it is a hub, else the hub it joined. */
function hubOf(site: { id: string; isHub: boolean; hubId?: string | null }): string | null {
  return site.isHub ? site.id : site.hubId ?? null
}

/** Events (spec 6.5.6): upcoming items of an Events list, or of every Events list of the site's hub; add to calendar (.ics), register. */
export function EventsView({ props }: { props: Props }) {
  const { site } = useWebPartEnv()
  const { t } = useTranslation()
  const qc = useQueryClient()
  const fromHub = str(props.source) === 'hub'
  const hubId = hubOf(site)
  const listId = str(props.listId)
  const key = fromHub ? `hub:${hubId ?? ''}` : listId
  const q = useQuery({
    queryKey: ['events', key, num(props.count, 5)],
    queryFn: () => (fromHub ? listHubEvents(hubId!, num(props.count, 5)) : listEvents(listId, num(props.count, 5))),
    enabled: fromHub ? !!hubId : !!listId, retry: 0,
  })
  const reg = useApiMutation(({ id, on }: { id: string; on: boolean }) => registerEvent(id, on), { onSuccess: () => void qc.invalidateQueries({ queryKey: ['events', key] }) })
  if (fromHub && !hubId) return <Empty description={t('news.noHub')} />
  if (!fromHub && !listId) return <Empty description={t('pages.pane.chooseList')} />
  if (q.isError) return null
  const compact = str(props.layout) === 'compact'
  return (
    <div>
      <Space style={{ justifyContent: 'space-between', width: '100%' }}>
        <Typography.Title level={4} style={{ margin: 0 }}>{str(props.title) || t('pages.webParts.events')}</Typography.Title>
        {!fromHub && <Link to={`/sites/${site.alias}/lists/${listId}`}>{t('pages.seeAll')}</Link>}
      </Space>
      {(q.data ?? []).length === 0 && !q.isLoading && <Empty description={t('news.noEvents')} />}
      <div className={compact ? undefined : 'bs-news-tiles'}>
        {(q.data ?? []).map((e) => {
          const start = e.start ? dayjs(e.start) : null
          return (
            <Card key={e.id} size="small" className="bs-event-card">
              <Space align="start">
                {start && <div className="bs-event-date" aria-hidden><span>{start.format('MMM')}</span><b>{start.format('D')}</b></div>}
                <div>
                  <Link to={`/sites/${e.siteAlias ?? site.alias}/lists/${e.listId}?item=${e.id}`}><b>{e.title}</b></Link>
                  <div><Typography.Text type="secondary"><CalendarOutlined /> {start ? (e.allDay ? start.format('L') : start.format('L LT')) : ''}{e.end ? ` – ${dayjs(e.end).format(e.allDay ? 'L' : 'LT')}` : ''}</Typography.Text></div>
                  {e.location && <div><Typography.Text type="secondary"><EnvironmentOutlined /> {e.location}</Typography.Text></div>}
                  {!compact && (
                    <Space style={{ marginTop: 6 }} wrap>
                      <Button size="small" onClick={() => void downloadIcs(e.id)}>{t('news.addToCalendar')}</Button>
                      <Button size="small" type={e.registered ? 'default' : 'primary'} loading={reg.isPending} onClick={() => reg.mutate({ id: e.id, on: !e.registered })}>
                        {e.registered ? t('news.unregister') : t('news.register')}
                      </Button>
                      <Typography.Text type="secondary">{t('news.registrations', { count: e.registrations })}</Typography.Text>
                      {e.onlineLink && <a href={e.onlineLink} target="_blank" rel="noopener noreferrer">{t('news.join')}</a>}
                    </Space>
                  )}
                </div>
              </Space>
            </Card>
          )
        })}
      </div>
    </div>
  )
}

/** Quick links (compact, filmstrip, grid, button, list, tiles). */
export function QuickLinksView({ props }: { props: Props }) {
  const { t } = useTranslation()
  const items = (Array.isArray(props.items) ? props.items : []) as { title: string; url: string; description?: string; fileId?: string }[]
  const layout = str(props.layout) || 'compact'
  const href = (u: string) => (/^https?:/i.test(u) ? { href: u, target: '_blank', rel: 'noopener noreferrer' } : { href: u })
  return (
    <nav aria-label={str(props.title) || t('pages.webParts.quickLinks')}>
      {str(props.title) && <Typography.Title level={4}>{str(props.title)}</Typography.Title>}
      <div className={`bs-quicklinks bs-quicklinks-${layout}`}>
        {items.map((l, i) =>
          layout === 'button' ? (
            <a key={i} {...href(l.url)} className="bs-button bs-button-primary">{l.title}</a>
          ) : (
            <a key={i} {...href(l.url)} className="bs-quicklink">
              {(layout === 'filmstrip' || layout === 'tiles' || layout === 'grid') && <Thumb fileId={l.fileId} height={layout === 'grid' ? 60 : 100} />}
              {layout !== 'filmstrip' && layout !== 'tiles' && layout !== 'grid' && <LinkOutlined aria-hidden />}
              <span>
                <b>{l.title}</b>
                {layout === 'list' && l.description && <Typography.Text type="secondary" style={{ display: 'block' }}>{l.description}</Typography.Text>}
              </span>
            </a>
          ),
        )}
      </div>
    </nav>
  )
}

/** Link with a preview (title, description; no third-party image is loaded). */
export function LinkView({ props }: { props: Props }) {
  const url = str(props.url)
  let host: string
  try {
    host = url ? new URL(url).host : ''
  } catch {
    host = ''
  }
  if (!url) return null
  return (
    <a href={url} target="_blank" rel="noopener noreferrer" className="bs-link-card">
      <b>{str(props.title) || url}</b>
      {str(props.description) && <span>{str(props.description)}</span>}
      <Typography.Text type="secondary">{host}</Typography.Text>
    </a>
  )
}

/** Sites: followed, frequent, or chosen. */
export function SitesView({ props }: { props: Props }) {
  const { site } = useWebPartEnv()
  const { t } = useTranslation()
  const source = str(props.source) || 'following'
  const hubId = source === 'hub' ? hubOf(site) : null
  const q = useQuery({
    queryKey: ['sites', 'webpart', source, hubId],
    queryFn: () => (hubId ? listSites('all', undefined, { hubId }) : listSites(source === 'frequent' ? 'frequent' : source === 'following' ? 'followed' : 'all')),
    enabled: source !== 'hub' || !!hubId,
  })
  if (source === 'hub' && !hubId) return <Empty description={t('news.noHub')} />
  const chosen = ids(props.siteIds)
  const items = (q.data ?? []).filter((s) => source !== 'selected' || chosen.includes(s.id)).slice(0, num(props.count, 6))
  return (
    <div>
      <Typography.Title level={4}>{str(props.title) || t('pages.webParts.sites')}</Typography.Title>
      {!q.isLoading && items.length === 0 && <Empty description={t('news.noSites')} />}
      <div className={str(props.layout) === 'compact' ? 'bs-sites-compact' : 'bs-news-tiles'}>
        {items.map((s) => (
          <Link key={s.id} to={`/sites/${s.alias}`} className="bs-site-card" style={{ borderTopColor: s.themePalette.primary }}>
            <Avatar shape="square" style={{ background: s.themePalette.primary, color: s.themePalette.onPrimary }}>{s.title.slice(0, 2).toUpperCase()}</Avatar>
            <span><b>{s.title}</b>{s.description && <Typography.Text type="secondary" ellipsis style={{ display: 'block' }}>{s.description}</Typography.Text>}</span>
          </Link>
        ))}
      </div>
    </div>
  )
}

export function SiteActivityView({ props }: { props: Props }) {
  const { site } = useWebPartEnv()
  const { t } = useTranslation()
  const q = useQuery({ queryKey: ['site-activity', site.id, num(props.count, 10)], queryFn: () => siteActivity(site.id, num(props.count, 10)) })
  return (
    <div>
      <Typography.Title level={4}>{str(props.title) || t('pages.webParts.siteActivity')}</Typography.Title>
      <SimpleList size="small" dataSource={q.data ?? []} locale={{ emptyText: t('news.noActivity') }} renderItem={(a) => (
        <SimpleList.Item>
          <SimpleList.Item.Meta
            title={a.url ? <Link to={a.url}>{a.name}</Link> : a.name}
            description={`${a.who ?? ''} · ${t(`news.actions.${a.action}`, { defaultValue: a.action })} · ${dayjs(a.at).format('L LT')}`}
          />
        </SimpleList.Item>
      )} />
    </div>
  )
}

export function SavedForLaterView({ props }: { props: Props }) {
  const { t } = useTranslation()
  const q = useQuery({ queryKey: ['pages', 'saved'], queryFn: listSavedForLater })
  return (
    <div>
      <Typography.Title level={4}>{str(props.title) || t('pages.webParts.savedForLater')}</Typography.Title>
      <SimpleList size="small" dataSource={(q.data ?? []).slice(0, num(props.count, 5))} locale={{ emptyText: t('news.noSaved') }} renderItem={(p) => (
        <SimpleList.Item><SimpleList.Item.Meta title={<Link to={`/sites/${p.siteAlias}/pages/${p.pageId}`}>{p.title}</Link>} description={p.siteTitle} /></SimpleList.Item>
      )} />
    </div>
  )
}

function useNow(intervalMs: number) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), intervalMs)
    return () => window.clearInterval(h)
  }, [intervalMs])
  return now
}

export function CountdownView({ props }: { props: Props }) {
  const { t } = useTranslation()
  const now = useNow(1000)
  const target = dayjs(str(props.target))
  if (!target.isValid()) return <Empty description={t('news.noDate')} />
  const left = target.valueOf() - now
  const done = left <= 0
  const d = Math.floor(left / 86_400_000), h = Math.floor((left % 86_400_000) / 3_600_000), m = Math.floor((left % 3_600_000) / 60_000), s = Math.floor((left % 60_000) / 1000)
  const body = (
    <Card size="small" className="bs-countdown">
      {str(props.title) && <Typography.Title level={4}>{str(props.title)}</Typography.Title>}
      {done ? <Typography.Title level={3}>{str(props.completedText) || t('news.countdownDone')}</Typography.Title> : (
        <Space size={24} wrap role="timer" aria-live="off">
          <Statistic title={t('news.days')} value={d} /><Statistic title={t('news.hours')} value={h} /><Statistic title={t('news.minutes')} value={m} /><Statistic title={t('news.seconds')} value={s} />
        </Space>
      )}
    </Card>
  )
  return str(props.url) ? <a href={str(props.url)}>{body}</a> : body
}

export function WorldClockView({ props }: { props: Props }) {
  const { t, i18n } = useTranslation()
  const now = useNow(30_000)
  const zones = (Array.isArray(props.zones) ? props.zones : []) as { zone: string; label?: string }[]
  return (
    <div>
      <Typography.Title level={4}>{str(props.title) || t('pages.webParts.worldClock')}</Typography.Title>
      <div className="bs-news-tiles">
        {zones.map((z) => {
          let time: string
          try {
            time = new Intl.DateTimeFormat(i18n.language, { timeZone: z.zone, hour: '2-digit', minute: '2-digit', weekday: 'short' }).format(now)
          } catch {
            time = '—'
          }
          return <Card key={z.zone} size="small"><Statistic title={z.label || z.zone} value={time} /></Card>
        })}
      </div>
    </div>
  )
}

function PersonLine({ p, descriptive }: { p: PersonCard; descriptive: boolean }) {
  const avatar = useFileUrl(p.avatarFileId ?? undefined)
  return (
    <Space align="start" className="bs-person">
      <Avatar size={descriptive ? 48 : 32} src={avatar} icon={<UserOutlined />} />
      <span>
        <b>{p.name}</b>
        {p.position && <Typography.Text type="secondary" style={{ display: 'block' }}>{p.position}</Typography.Text>}
        {descriptive && p.unit && <Typography.Text type="secondary" style={{ display: 'block' }}>{p.unit}</Typography.Text>}
        {descriptive && p.email && <a href={`mailto:${p.email}`} style={{ display: 'block' }}>{p.email}</a>}
      </span>
    </Space>
  )
}

export function PeopleView({ props }: { props: Props }) {
  const { t } = useTranslation()
  const userIds = ids(props.userIds)
  const q = useQuery({ queryKey: ['people', userIds], queryFn: () => getPeople(userIds), enabled: userIds.length > 0 })
  return (
    <div>
      <Typography.Title level={4}>{str(props.title) || t('pages.webParts.people')}</Typography.Title>
      <div className="bs-news-tiles">{(q.data ?? []).map((p) => <PersonLine key={p.id} p={p} descriptive={str(props.layout) === 'descriptive'} />)}</div>
    </div>
  )
}

/** Org chart (from the directory's manager relation): the managers above, the person, the direct reports. */
export function OrgChartView({ props }: { props: Props }) {
  const { t } = useTranslation()
  const userId = str(props.userId)
  const q = useQuery({ queryKey: ['org-chart', userId], queryFn: () => orgChart(userId), enabled: !!userId })
  if (!userId) return <Empty description={t('news.choosePerson')} />
  const c = q.data
  return (
    <div className="bs-orgchart">
      <Typography.Title level={4}>{str(props.title) || t('pages.webParts.orgChart')}</Typography.Title>
      {c && (
        <ol className="bs-orgchart-chain">
          {c.managers.map((m) => <li key={m.id}><PersonLine p={m} descriptive={false} /></li>)}
          <li className="bs-orgchart-me"><PersonLine p={c.person} descriptive /></li>
          {props.showReports !== false && c.reports.length > 0 && (
            <li><ul className="bs-orgchart-reports">{c.reports.map((r) => <li key={r.id}><PersonLine p={r} descriptive={false} /></li>)}</ul></li>
          )}
        </ol>
      )}
    </div>
  )
}

/** Quick stats: the exact count of a list's items (and per value of a column), trimmed. */
export function QuickStatsView({ props }: { props: Props }) {
  const { t } = useTranslation()
  const listId = str(props.listId)
  const groupBy = str(props.groupBy) || undefined
  const q = useQuery({ queryKey: ['list-stats', listId, groupBy], queryFn: () => listStats(listId, [], groupBy), enabled: !!listId, retry: 0 })
  if (!listId) return <Empty description={t('pages.pane.chooseList')} />
  if (q.isError) return null
  const groups = q.data?.groups ?? []
  const display = str(props.display)
  const chart = groupBy && (display === 'bar' || display === 'pie') ? display : null
  return (
    <Card size="small">
      {str(props.title) && <Typography.Title level={4}>{str(props.title)}</Typography.Title>}
      {chart && groups.length > 0 && (
        <Suspense fallback={<Skeleton active />}>
          <StatsChart kind={chart} slices={groups.map((g) => ({ label: g.value ?? t('lists.grid.blank'), count: g.count }))} />
        </Suspense>
      )}
      <Space size={32} wrap>
        <Statistic title={str(props.label) || t('news.total')} value={q.data?.count ?? 0} />
        {groups.slice(0, 8).map((g) => <Statistic key={String(g.value)} title={g.value ?? t('lists.grid.blank')} value={g.count} />)}
      </Space>
    </Card>
  )
}

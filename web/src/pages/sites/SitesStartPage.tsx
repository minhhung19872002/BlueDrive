import { useState } from 'react'
import { Avatar, Button, Card, Col, Empty, Input, Row, Segmented, Select, Skeleton, Space, Tag, Typography } from 'antd'
import SimpleList from '@/components/SimpleList'
import { PlusOutlined, StarFilled } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { listHubs, listSites, siteKeys, type SiteCard, type SiteType } from '@/api/sites'
import { getNews } from '@/api/news'
import { listRecent } from '@/api/drive'
import { hostKind } from '@/api/identity'
import { listRecentLists } from '@/api/lists'
import { listSavedForLater } from '@/api/pages'
import { GlobalNavigationEditor } from '@/features/sites/GlobalNavigation'
import dayjs from 'dayjs'
import PageHeader from '@/components/PageHeader'
import SiteSearchBox from '@/features/search/SiteSearchBox'
import CreateSiteModal from '@/features/sites/CreateSiteModal'
import { useEntitlements } from '@/features/sites/hooks'
import { themeVariables } from '@/features/sites/siteLinks'

type Kind = 'frequent' | 'followed' | 'suggested' | 'all'

function SiteCardView({ site }: { site: SiteCard }) {
  const { t } = useTranslation()
  return (
    <Link to={`/sites/${site.alias}`} style={{ display: 'block', height: '100%' }}>
      <Card hoverable className="bs-site-card" styles={{ body: { padding: 12 } }} style={themeVariables(site.themePalette)}>
        <div className="bs-site-card-banner" style={{ margin: -12, marginBottom: 12, borderRadius: '8px 8px 0 0' }}>
          {site.logoUrl ? (
            <img src={site.logoUrl} alt="" style={{ maxHeight: 36, maxWidth: 120, objectFit: 'contain' }} />
          ) : (
            <Avatar shape="square" style={{ background: 'var(--site-on-primary)', color: 'var(--site-primary)' }}>
              {site.title.slice(0, 2).toUpperCase()}
            </Avatar>
          )}
        </div>
        <Space orientation="vertical" size={2} style={{ width: '100%' }}>
          <Typography.Text strong ellipsis={{ tooltip: site.title }}>
            {site.following && <StarFilled style={{ color: '#d48806', marginInlineEnd: 4 }} aria-label={t('sites.following')} />}
            {site.title}
          </Typography.Text>
          <Space size={4} wrap>
            <Tag>{t(`sites.types.${site.type}`)}</Tag>
            {site.isHub && <Tag color="purple">{t('sites.hub')}</Tag>}
          </Space>
          {site.description && (
            <Typography.Paragraph type="secondary" ellipsis={{ rows: 2 }} style={{ margin: 0, fontSize: 12 }}>
              {site.description}
            </Typography.Paragraph>
          )}
        </Space>
      </Card>
    </Link>
  )
}

/** BlueSite start page (S-703, S-116 in Phase 1): sites I visit, follow, can open; "Tạo site". */
export default function SitesStartPage() {
  const { t } = useTranslation()
  const entitlements = useEntitlements()
  // At BlueSite's own address these are in its menu.
  const own = hostKind() === 'site'
  const admin = !own && entitlements.data?.canAdministerSites
  const [kind, setKind] = useState<Kind>('frequent')
  const [query, setQuery] = useState('')
  const [creating, setCreating] = useState(false)
  const [hubId, setHubId] = useState<string>()
  const [type, setType] = useState<SiteType>()
  const [globalNav, setGlobalNav] = useState(false)
  // The site directory (spec 6.7.5): every site I can open, filtered by hub and type.
  const sites = useQuery({ queryKey: [...siteKeys.list(kind, query), hubId, type], queryFn: () => listSites(kind, query || undefined, { hubId, type }) })
  const hubs = useQuery({ queryKey: ['hubs'], queryFn: listHubs })
  // Start page (spec 6.7.3): news from my sites and recent files beside the sites.
  const news = useQuery({ queryKey: ['news', 'forMe', 'start'], queryFn: () => getNews({ source: 'forMe', take: 6 }) })
  const files = useQuery({ queryKey: ['recent-files', 'start'], queryFn: () => listRecent(8) })
  const recentLists = useQuery({ queryKey: ['lists', 'recent', 6], queryFn: () => listRecentLists(6) })
  // SharePoint start page's "Saved for later" (SP-008): pages and news the person saved, newest first.
  const saved = useQuery({ queryKey: ['pages', 'saved'], queryFn: listSavedForLater })

  return (
    <>
      <PageHeader
        title={t('sites.start.title')}
        description={t('sites.start.description')}
        extra={
          <Space wrap>
            {!own && <SiteSearchBox className="bs-search-wide" />}
            {!own && (
              <Link to="/sites/requests">
                <Button>{t('sites.requests.mine')}</Button>
              </Link>
            )}
            {entitlements.data?.canAdministerSites && <Button onClick={() => setGlobalNav(true)}>{t('hubs.global')}</Button>}
            {!own && <Link to="/sites/developer"><Button>{t('siteAdmin.developer.title')}</Button></Link>}
            {!own && <Link to="/sites/admin/term-store"><Button>{t('taxonomy.title')}</Button></Link>}
            {admin && <Link to="/sites/admin/sites"><Button>{t('siteAdmin.title')}</Button></Link>}
            {admin && <Link to="/sites/admin/search"><Button>{t('siteSearch.admin.open')}</Button></Link>}
            {admin && <Link to="/sites/admin/content-types"><Button>{t('taxonomy.contentTypes')}</Button></Link>}
            {admin && (
              <Link to="/sites/admin/requests">
                <Button>{t('sites.requests.pendingTitle')}</Button>
              </Link>
            )}
            {entitlements.data?.canCreateSites && (
              <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>
                {t('sites.create.button')}
              </Button>
            )}
          </Space>
        }
      />
      <Space wrap style={{ marginBottom: 16 }}>
        <Segmented<Kind>
          value={kind}
          onChange={setKind}
          options={[
            { value: 'frequent', label: t('sites.start.frequent') },
            { value: 'followed', label: t('sites.start.followed') },
            { value: 'suggested', label: t('sites.start.suggested') },
            { value: 'all', label: t('sites.start.all') },
          ]}
        />
        <Input.Search allowClear placeholder={t('sites.start.search')} onSearch={setQuery} style={{ width: 260 }} />
        {kind === 'all' && (
          <>
            <Select allowClear style={{ width: 200 }} placeholder={t('hubs.filterHub')} value={hubId} onChange={setHubId} options={(hubs.data ?? []).map((h) => ({ value: h.id, label: h.title }))} aria-label={t('hubs.filterHub')} />
            <Select allowClear style={{ width: 180 }} placeholder={t('hubs.filterType')} value={type} onChange={setType} aria-label={t('hubs.filterType')}
              options={[{ value: 'team', label: t('sites.types.team') }, { value: 'communication', label: t('sites.types.communication') }]} />
          </>
        )}
      </Space>
      {sites.isLoading ? (
        <Skeleton active />
      ) : (sites.data ?? []).length === 0 ? (
        <Empty description={t(`sites.start.empty.${kind}`)} />
      ) : (
        <Row gutter={[16, 16]}>
          {sites.data!.map((s) => (
            <Col key={s.id} xs={24} sm={12} md={8} xl={6}>
              <SiteCardView site={s} />
            </Col>
          ))}
        </Row>
      )}
      <Row gutter={[16, 16]} style={{ marginTop: 24 }}>
        <Col xs={24} lg={14}>
          <Card size="small" title={t('hubs.newsForMe')}>
            <SimpleList size="small" dataSource={news.data ?? []} locale={{ emptyText: t('news.empty') }} renderItem={(n) => (
              <SimpleList.Item>
                <SimpleList.Item.Meta title={n.isLink && n.linkUrl ? <a href={n.linkUrl} target="_blank" rel="noopener noreferrer">{n.title}</a> : <Link to={`/sites/${n.siteAlias}/pages/${n.pageId}`}>{n.title}</Link>}
                  description={`${n.siteTitle}${n.publishedAt ? ` · ${dayjs(n.publishedAt).format('L')}` : ''}`} />
              </SimpleList.Item>
            )} />
          </Card>
          <Card size="small" title={t('pages.webParts.savedForLater')} style={{ marginTop: 16 }}>
            <SimpleList size="small" dataSource={(saved.data ?? []).slice(0, 8)} locale={{ emptyText: t('news.noSaved') }} renderItem={(p) => (
              <SimpleList.Item>
                <SimpleList.Item.Meta title={<Link to={`/sites/${p.siteAlias}/pages/${p.pageId}`}>{p.title}</Link>}
                  description={`${p.siteTitle} · ${dayjs(p.savedAt).format('L')}`} />
              </SimpleList.Item>
            )} />
          </Card>
        </Col>
        <Col xs={24} lg={10}>
          <Card size="small" title={t('hubs.recentFiles')}>
            <SimpleList size="small" dataSource={files.data ?? []} locale={{ emptyText: t('news.nothing') }} renderItem={(f) => (
              <SimpleList.Item><SimpleList.Item.Meta title={f.name} description={dayjs(f.updatedAt ?? f.createdAt).format('L LT')} /></SimpleList.Item>
            )} />
          </Card>
          <Card size="small" title={t('lists.recent.card')} extra={<Link to="/lists">{t('lists.recent.all')}</Link>} style={{ marginTop: 16 }}>
            <SimpleList size="small" dataSource={recentLists.data ?? []} locale={{ emptyText: t('lists.recent.empty') }} renderItem={(l) => (
              <SimpleList.Item>
                <SimpleList.Item.Meta title={<Link to={`/sites/${l.siteAlias}/lists/${l.id}`}>{l.title}</Link>} description={l.siteTitle} />
              </SimpleList.Item>
            )} />
          </Card>
        </Col>
      </Row>
      {globalNav && <GlobalNavigationEditor onClose={() => setGlobalNav(false)} />}
      <CreateSiteModal open={creating} onClose={() => setCreating(false)} />
    </>
  )
}

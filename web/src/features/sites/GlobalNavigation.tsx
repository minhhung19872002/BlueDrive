import { useState } from 'react'
import { Button, Drawer, Empty, Menu, Modal, Spin, Tabs, Typography } from 'antd'
import { CompassOutlined, HomeOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { listRecent } from '@/api/drive'
import { listRecentLists } from '@/api/lists'
import { getNews } from '@/api/news'
import { getGlobalNavigation, getSiteByAlias, listSites, saveGlobalNavigation, siteKeys, type NavigationNode, type SiteCard } from '@/api/sites'
import SimpleList from '@/components/SimpleList'
import { formatDateTime } from '@/utils/format'
import NavigationEditor from './settings/NavigationEditor'
import { nodeTitle } from './siteLinks'

function toItems(nodes: NavigationNode[], lang: string): { key: string; label: string; children?: ReturnType<typeof toItems> }[] {
  return nodes.map((n) => ({ key: n.id, label: nodeTitle(n, lang), children: n.children.length ? toItems(n.children, lang) : undefined }))
}

function find(nodes: NavigationNode[], id: string): NavigationNode | undefined {
  for (const n of nodes) {
    if (n.id === id) return n
    const c = find(n.children, id)
    if (c) return c
  }
  return undefined
}

type AppBarTab = 'global' | 'sites' | 'news' | 'files' | 'lists'

/** One pane of the app bar: a short list of links, read when the pane is first shown. */
function LinkList({ rows, loading, empty }: { rows: { key: string; title: string; note?: string; to: string; external?: boolean }[]; loading: boolean; empty: string }) {
  return (
    <SimpleList size="small" loading={loading} dataSource={rows} locale={{ emptyText: empty }} renderItem={(r) => (
      <SimpleList.Item>
        <SimpleList.Item.Meta
          title={r.external ? <a href={r.to} target="_blank" rel="noopener noreferrer">{r.title}</a> : <Link to={r.to}>{r.title}</Link>}
          description={r.note}
        />
      </SimpleList.Item>
    )} />
  )
}

function MySites() {
  const { t } = useTranslation()
  const frequent = useQuery({ queryKey: siteKeys.list('frequent', ''), queryFn: () => listSites('frequent') })
  const followed = useQuery({ queryKey: siteKeys.list('followed', ''), queryFn: () => listSites('followed') })
  const rows = (sites: SiteCard[] | undefined) => (sites ?? []).slice(0, 8).map((s) => ({ key: s.id, title: s.title, note: t(`sites.types.${s.type}`), to: `/sites/${s.alias}` }))
  return (
    <>
      <Typography.Title level={5}>{t('sites.start.frequent')}</Typography.Title>
      <LinkList rows={rows(frequent.data)} loading={frequent.isLoading} empty={t('sites.start.empty.frequent')} />
      <Typography.Title level={5} style={{ marginTop: 16 }}>{t('sites.start.followed')}</Typography.Title>
      <LinkList rows={rows(followed.data)} loading={followed.isLoading} empty={t('sites.start.empty.followed')} />
      <Link to="/sites" className="bs-appbar-all">{t('hubs.appBar.allSites')}</Link>
    </>
  )
}

function MyNews() {
  const { t } = useTranslation()
  const news = useQuery({ queryKey: ['news', 'forMe', 'appbar'], queryFn: () => getNews({ source: 'forMe', take: 10 }) })
  return (
    <LinkList loading={news.isLoading} empty={t('news.empty')} rows={(news.data ?? []).map((n) => ({
      key: n.pageId,
      title: n.title,
      note: `${n.siteTitle}${n.publishedAt ? ` · ${formatDateTime(n.publishedAt)}` : ''}`,
      external: n.isLink && !!n.linkUrl,
      to: n.isLink && n.linkUrl ? n.linkUrl : `/sites/${n.siteAlias}/pages/${n.pageId}`,
    }))} />
  )
}

function MyFiles() {
  const { t } = useTranslation()
  const files = useQuery({ queryKey: ['recent-files', 'appbar'], queryFn: () => listRecent(10) })
  return (
    <>
      <LinkList loading={files.isLoading} empty={t('news.nothing')} rows={(files.data ?? []).filter((f) => f.type === 'file').map((f) => ({
        key: f.id, title: f.name, note: formatDateTime(f.updatedAt ?? f.createdAt), to: `/files/${f.id}`,
      }))} />
      <Link to="/recent" className="bs-appbar-all">{t('lists.recent.all')}</Link>
    </>
  )
}

function MyLists() {
  const { t } = useTranslation()
  const lists = useQuery({ queryKey: ['lists', 'recent', 10], queryFn: () => listRecentLists(10) })
  return (
    <>
      <LinkList loading={lists.isLoading} empty={t('lists.recent.empty')} rows={(lists.data ?? []).map((l) => ({ key: l.id, title: l.title, note: l.siteTitle, to: `/sites/${l.siteAlias}/lists/${l.id}` }))} />
      <Link to="/lists" className="bs-appbar-all">{t('lists.recent.all')}</Link>
    </>
  )
}

/**
 * SharePoint's app bar (SP-026): one button on every screen opening the organisation's global navigation (spec 6.7.2, audience-trimmed
 * by the server; only when a home site has one), my sites, my news, my files and my lists.
 */
export function AppBarButton() {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const location = useLocation()
  const [openAt, setOpenAt] = useState<string | null>(null)
  const [chosen, setChosen] = useState<AppBarTab>()
  // Following a link goes to another address: the drawer belongs to the one it was opened on.
  const open = openAt === location.key
  const nav = useQuery({ queryKey: ['global-navigation'], queryFn: () => getGlobalNavigation(), staleTime: 5 * 60_000 })
  const hasGlobal = !!nav.data && (!!nav.data.homeSiteId || nav.data.nodes.length > 0)
  const tab = chosen ?? (hasGlobal ? 'global' : 'sites')
  const close = () => setOpenAt(null)
  const go = (n: NavigationNode | undefined) => {
    if (!n) return
    if (n.targetKind === 'url' && n.url) {
      if (/^https?:/i.test(n.url)) window.open(n.url, n.openInNewTab ? '_blank' : '_self', 'noopener,noreferrer')
      else navigate(n.url)
    } else if (n.targetKind === 'site' && n.url) navigate(n.url)
    close()
  }
  return (
    <>
      <Button type="text" icon={<CompassOutlined />} aria-label={t('hubs.appBar.title')} onClick={() => setOpenAt(location.key)} />
      <Drawer open={open} onClose={close} placement="left" size={400} title={t('hubs.appBar.title')} destroyOnHidden>
        <Tabs
          size="small"
          activeKey={tab}
          onChange={(k) => setChosen(k as AppBarTab)}
          items={[
            ...(hasGlobal
              ? [{
                  key: 'global',
                  label: t('hubs.global'),
                  children: (
                    <>
                      {nav.data!.homeSiteAlias && (
                        <Link to={`/sites/${nav.data!.homeSiteAlias}`} onClick={close} className="bs-global-home">
                          <HomeOutlined /> {nav.data!.homeSiteTitle}
                        </Link>
                      )}
                      <Menu mode="inline" selectable={false} items={toItems(nav.data!.nodes, i18n.language)} onClick={({ key }) => go(find(nav.data!.nodes, key))} />
                    </>
                  ),
                }]
              : []),
            { key: 'sites', label: t('hubs.appBar.sites'), children: <MySites /> },
            { key: 'news', label: t('hubs.appBar.news'), children: <MyNews /> },
            { key: 'files', label: t('hubs.appBar.files'), children: <MyFiles /> },
            { key: 'lists', label: t('hubs.appBar.lists'), children: <MyLists /> },
          ]}
        />
      </Drawer>
    </>
  )
}

/** Editing the global navigation (site administrators): the links live on the home site. */
export function GlobalNavigationEditor({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const nav = useQuery({ queryKey: ['global-navigation', 'edit'], queryFn: () => getGlobalNavigation(true) })
  const alias = nav.data?.homeSiteAlias
  const home = useQuery({ queryKey: ['sites', 'by-alias', alias], queryFn: () => getSiteByAlias(alias!), enabled: !!alias })
  return (
    <Modal open width={760} title={t('hubs.global')} footer={null} onCancel={() => { void qc.invalidateQueries({ queryKey: ['global-navigation'] }); onClose() }}>
      {nav.isLoading || home.isLoading ? <Spin /> : !alias ? <Empty description={t('hubs.noHomeSite')} /> : home.data?.site ? (
        <>
          <Typography.Paragraph type="secondary">{t('hubs.globalHint')}</Typography.Paragraph>
          <NavigationEditor site={home.data.site} area="global" load={async () => (await getGlobalNavigation(true)).nodes} save={saveGlobalNavigation} />
        </>
      ) : null}
    </Modal>
  )
}

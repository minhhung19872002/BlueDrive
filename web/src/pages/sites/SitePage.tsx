import { useEffect, useMemo, useState } from 'react'
import { Button, Card, Col, Progress, Result, Row, Skeleton, Space, Switch, Table, Tabs, Typography } from 'antd'
import { DeleteOutlined, FileTextOutlined, FolderOpenOutlined, LockOutlined, PlusOutlined, UnorderedListOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { setOrgNewsSite } from '@/api/news'
import { useApiMutation } from '@/hooks/useApiMutation'
import { isAxiosError } from 'axios'
import { useTranslation } from 'react-i18next'
import SiteAnalyticsScreen from '@/features/analytics/SiteAnalyticsScreen'
import SiteAccessReviewTab from '@/features/siteAdmin/SiteAccessReviewTab'
import { Link, Navigate, Route, Routes, useNavigate, useParams } from 'react-router-dom'
import { getWorkspace } from '@/api/workspaces'
import { qk } from '@/api/queryKeys'
import { getSiteContents, siteKeys, type Site, type SiteLibrary } from '@/api/sites'
import FileExplorer from '@/features/drive/explorer/FileExplorer'
import { useFolderSearchParam } from '@/features/drive/useFolderSearchParam'
import { useOfficeNewExtensions } from '@/features/office/useOfficeNewMenu'
import NavigationEditor from '@/features/sites/settings/NavigationEditor'
import SiteHubTab from '@/features/sites/settings/SiteHubTab'
import ContentTypesScreen from '@/features/lists/ContentTypesScreen'
import { SiteDangerTab, SiteInfoTab, SiteLookTab, SiteRegionalTab, SiteTemplateTab } from '@/features/sites/settings/SiteSettingsTabs'
import SiteChrome from '@/features/sites/SiteChrome'
import PageScreen from '@/features/pages/PageScreen'
import ListScreen from '@/features/lists/ListScreen'
import NewsScreen from '@/features/pages/NewsScreen'
import ListSettingsScreen from '@/features/lists/ListSettingsScreen'
import CreateListModal from '@/features/lists/CreateListModal'
import DeletedListsButton from '@/features/lists/DeletedListsButton'
import { listKeys, siteLists } from '@/api/lists'
import ApprovalFlowEditor from '@/features/pages/ApprovalFlowEditor'
import SitePagesView from '@/features/pages/SitePagesView'
import { getPageBySlug } from '@/api/pages'
import { useSiteByAlias } from '@/features/sites/hooks'
import WorkspaceMembersDrawer from '@/features/workspaces/WorkspaceMembersDrawer'
import WorkspacePermissionsTab from '@/features/workspaces/WorkspacePermissionsTab'
import WorkspaceSharingTab from '@/features/workspaces/WorkspaceSharingTab'
import SiteColumnsScreen from '@/features/lists/SiteColumns'
import TermStoreScreen from '@/features/lists/TermStoreScreen'
import { formatBytes, formatDateTime, percentOf } from '@/utils/format'

/** The default library ("Tài liệu") has no folder; libraries of their own are top folders. */
function libraryFolder(libraryId: string | undefined, libraries: SiteLibrary[]): string | null {
  const lib = libraries.find((l) => l.id === libraryId)
  return lib?.folderId ?? (libraryId && libraryId !== libraries.find((l) => l.isDefault)?.id ? libraryId : null)
}

function SiteLibraryView({ site }: { site: Site }) {
  const { libraryId } = useParams<{ libraryId: string }>()
  const contents = useQuery({ queryKey: siteKeys.contents(site.id), queryFn: () => getSiteContents(site.id) })
  const [folderId, setFolderId] = useFolderSearchParam()
  const office = useOfficeNewExtensions()
  const root = contents.data ? libraryFolder(libraryId, contents.data.libraries) : null
  if (!contents.data) return <Skeleton active />
  return <FileExplorer workspaceId={site.spaceId} folderId={folderId ?? root} onFolderChange={(f) => setFolderId(f === root ? null : f)} extraNewMenuItems={office} />
}

/** "Nội dung site" (S-110): libraries with their size and items, usage, the trash. */
function SiteContentsView({ site }: { site: Site }) {
  const { t } = useTranslation()
  const contents = useQuery({ queryKey: siteKeys.contents(site.id), queryFn: () => getSiteContents(site.id) })
  const lists = useQuery({ queryKey: listKeys.site(site.id), queryFn: () => siteLists(site.id) })
  const [creating, setCreating] = useState(false)
  const c = contents.data
  return (
    <Space orientation="vertical" size={16} style={{ width: '100%' }}>
      <Space wrap style={{ justifyContent: 'space-between', width: '100%' }}>
        <Typography.Title level={4} style={{ margin: 0 }}>
          {t('sites.contents.title')}
        </Typography.Title>
        <Space wrap>
          {site.rights.manageLists && <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>{t('lists.create.title')}</Button>}
          {site.rights.manageLists && <DeletedListsButton siteId={site.id} />}
          <Link to={`/trash?workspace=${site.spaceId}`}>
            <Button icon={<DeleteOutlined />}>{t('sites.contents.trash')}</Button>
          </Link>
        </Space>
      </Space>
      {creating && <CreateListModal site={site} onClose={() => setCreating(false)} />}
      {c && (
        <Card size="small">
          <Space style={{ justifyContent: 'space-between', width: '100%' }} wrap>
            <Link to={`/sites/${site.alias}/pages`}>
              <FileTextOutlined /> {t('pages.list.title')} ({c.pageCount})
            </Link>
          </Space>
        </Card>
      )}
      {c && (
        <Card size="small">
          <Space style={{ justifyContent: 'space-between', width: '100%' }} wrap>
            <Typography.Text>{t('sites.contents.usage', { used: formatBytes(c.usedBytes), quota: formatBytes(c.quotaBytes) })}</Typography.Text>
            {site.rights.manage && <Link to={`/storage?workspaceId=${site.spaceId}&view=folders`}>{t('sites.contents.storageMetrics')}</Link>}
          </Space>
          <Progress percent={percentOf(c.usedBytes, c.quotaBytes)} size="small" />
        </Card>
      )}
      <Table<SiteLibrary & { kind: 'library' | 'list' }>
        rowKey="id"
        loading={contents.isLoading}
        dataSource={[
          ...(c?.libraries ?? []).map((l) => ({ ...l, kind: 'library' as const })),
          ...(lists.data ?? []).map((l) => ({ id: l.id, name: l.title, itemCount: l.itemCount, sizeBytes: 0, modifiedAt: l.updatedAt, kind: 'list' as const }) as unknown as SiteLibrary & { kind: 'list' }),
        ]}
        pagination={false}
        scroll={{ x: 600 }}
        columns={[
          {
            title: t('sites.contents.name'),
            dataIndex: 'name',
            render: (v: string, r) => (
              <Link to={r.kind === 'list' ? `/sites/${site.alias}/lists/${r.id}` : `/sites/${site.alias}/lib/${r.id}`}>
                {r.kind === 'list' ? <UnorderedListOutlined /> : <FolderOpenOutlined />} {v}
              </Link>
            ),
          },
          { title: t('sites.contents.kind'), key: 'kind', render: (_, r) => (r.kind === 'list' ? t('lists.kind') : t('sites.contents.documentLibrary')) },
          { title: t('sites.contents.items'), dataIndex: 'itemCount' },
          { title: t('sites.contents.size'), dataIndex: 'sizeBytes', render: (v: number, r) => (r.kind === 'list' ? '' : formatBytes(v)) },
          { title: t('sites.contents.modified'), dataIndex: 'modifiedAt', render: (v?: string | null) => formatDateTime(v) },
        ]}
      />
    </Space>
  )
}

/** Phase 1 home: the site's description and its documents (pages arrive with Phase 2). */
function SiteHome({ site }: { site: Site }) {
  const { t } = useTranslation()
  const [folderId, setFolderId] = useFolderSearchParam()
  const office = useOfficeNewExtensions()
  return (
    <Space orientation="vertical" size={16} style={{ width: '100%' }}>
      {site.description && site.header.layout !== 'extended' && <Typography.Paragraph style={{ fontSize: 16, margin: 0 }}>{site.description}</Typography.Paragraph>}
      <Typography.Title level={4} style={{ margin: 0 }}>
        {t('sites.home.documents')}
      </Typography.Title>
      <FileExplorer workspaceId={site.spaceId} folderId={folderId} onFolderChange={setFolderId} extraNewMenuItems={office} />
    </Space>
  )
}

function SiteSettings({ site }: { site: Site }) {
  const { t } = useTranslation()
  const [tab, setTab] = useState(() => new URLSearchParams(window.location.search).get('tab') ?? 'info')
  const [membersOpen, setMembersOpen] = useState(false)
  const ws = useQuery({ queryKey: qk.workspace(site.spaceId), queryFn: () => getWorkspace(site.spaceId), enabled: site.rights.manage })
  const items = useMemo(
    () => [
      { key: 'info', label: t('sites.settings.info'), children: <SiteInfoTab site={site} /> },
      { key: 'look', label: t('sites.settings.look'), children: <SiteLookTab site={site} /> },
      { key: 'navigation', label: t('sites.settings.navigation'), children: <NavigationEditor site={site} area="site" /> },
      ...(site.type === 'communication' ? [{ key: 'footer', label: t('sites.settings.footerNavigation'), children: <NavigationEditor site={site} area="footer" /> }] : []),
      { key: 'regional', label: t('sites.settings.regional'), children: <SiteRegionalTab site={site} /> },
      { key: 'approval', label: t('pages.flow.title'), children: <ApprovalFlowEditor site={site} /> },
      ...(site.rights.manageLists ? [{ key: 'types', label: t('taxonomy.contentTypes'), children: <ContentTypesScreen scope="site" siteId={site.id} /> }] : []),
      ...(site.rights.manageLists ? [{ key: 'columns', label: t('taxonomy.siteColumns.title'), children: <SiteColumnsScreen siteId={site.id} /> }] : []),
      ...(site.rights.manage ? [{ key: 'terms', label: t('taxonomy.title'), children: <TermStoreScreen siteId={site.id} canCreate /> }] : []),
      ...(site.rights.administer ? [{ key: 'news', label: t('news.orgNewsTab'), children: <OrgNewsTab site={site} /> }] : []),
      ...(site.rights.manage || site.rights.administer || (site.isHub && site.rights.design) ? [{ key: 'hub', label: t('hubs.tab'), children: <SiteHubTab site={site} /> }] : []),
      { key: 'templates', label: t('sites.settings.templates'), children: <SiteTemplateTab site={site} /> },
      ...(site.rights.manage
        ? [
            {
              key: 'members',
              label: t('sites.settings.members'),
              children: (
                <Space orientation="vertical">
                  <Typography.Text type="secondary">{t('sites.settings.membersHint')}</Typography.Text>
                  <Button type="primary" disabled={!ws.data} onClick={() => setMembersOpen(true)}>
                    {t('sites.settings.manageMembers')}
                  </Button>
                </Space>
              ),
            },
            { key: 'permissions', label: t('sites.settings.permissions'), children: <WorkspacePermissionsTab workspaceId={site.spaceId} /> },
          ]
        : []),
      // SP-040: who may share files, folders and the site (the policy of the site's Space).
      ...(site.rights.managePermissions || site.rights.administer ? [{ key: 'sharing', label: t('sites.settings.sharing'), children: <WorkspaceSharingTab workspaceId={site.spaceId} /> }] : []),
      ...(site.rights.managePermissions || site.rights.administer ? [{ key: 'access-review', label: t('siteAdmin.accessTab'), children: <SiteAccessReviewTab site={site} /> }] : []),
      { key: 'danger', label: t('sites.settings.danger'), children: <SiteDangerTab site={site} /> },
    ],
    [site, t, ws.data],
  )
  return (
    <>
      <Typography.Title level={4}>{t('sites.settings.title')}</Typography.Title>
      <Tabs activeKey={tab} onChange={setTab} items={items} />
      {ws.data && <WorkspaceMembersDrawer workspace={ws.data} open={membersOpen} onClose={() => setMembersOpen(false)} />}
    </>
  )
}

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

/** /sites/{alias}/pages/{id | slug}: a page by its id, or by its address in the viewer's language. */
function OrgNewsTab({ site }: { site: Site }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const toggle = useApiMutation((on: boolean) => setOrgNewsSite(site.id, on), { successMessage: t('news.orgNewsSaved'), onSuccess: () => void qc.invalidateQueries({ queryKey: ['sites'] }) })
  return (
    <Space orientation="vertical">
      <Typography.Paragraph>{t('news.orgNewsExplain')}</Typography.Paragraph>
      <Space>
        <Switch checked={site.isOrgNewsSite} loading={toggle.isPending} onChange={(on) => toggle.mutate(on)} aria-label={t('news.orgNewsTab')} />
        <Typography.Text>{t('news.orgNewsTab')}</Typography.Text>
      </Space>
    </Space>
  )
}

function ListRoute({ site, settings = false }: { site: Site; settings?: boolean }) {
  const { listId = '' } = useParams()
  return settings ? <ListSettingsScreen site={site} listId={listId} /> : <ListScreen key={listId} site={site} listId={listId} />
}

function PageRoute({ site }: { site: Site }) {
  const { pageKey = '' } = useParams<{ pageKey: string }>()
  const { i18n } = useTranslation()
  const bySlug = useQuery({ queryKey: ['pages', 'slug', site.id, pageKey, i18n.language], queryFn: () => getPageBySlug(site.id, pageKey, i18n.language), enabled: !GUID.test(pageKey), retry: 0 })
  if (GUID.test(pageKey)) return <PageScreen key={pageKey} site={site} pageId={pageKey} />
  if (bySlug.isLoading) return <Skeleton active />
  if (!bySlug.data) return <Result status="404" />
  return <PageScreen key={bySlug.data.summary.id} site={site} pageId={bySlug.data.summary.id} />
}

/** /sites/{alias}/… : a site with its frame; an earlier address redirects, a locked site says so. */
export default function SitePage() {
  const { t } = useTranslation()
  const { alias = '' } = useParams<{ alias: string }>()
  const navigate = useNavigate()
  const lookup = useSiteByAlias(alias)
  const redirect = lookup.data?.redirectTo

  useEffect(() => {
    if (redirect) navigate(window.location.pathname.replace(`/sites/${alias}`, `/sites/${redirect}`) + window.location.search, { replace: true })
  }, [redirect, alias, navigate])
  // S-113: a site locked "no access" sends its visits where the organisation chose (https, checked by the server).
  const lockedTo = isAxiosError(lookup.error) && lookup.error.response?.status === 403 ? (lookup.error.response.data as { redirectUrl?: string } | undefined)?.redirectUrl : undefined
  useEffect(() => {
    if (lockedTo?.startsWith('https://')) window.location.replace(lockedTo)
  }, [lockedTo])

  if (lookup.isLoading || redirect) return <Skeleton active />
  if (lookup.error) {
    const status = isAxiosError(lookup.error) ? lookup.error.response?.status : undefined
    if (status === 403) return <Result icon={<LockOutlined />} status="403" title={t('sites.locked.title')} subTitle={t('sites.locked.hint')}
      extra={lockedTo ? <a href={lockedTo}>{lockedTo}</a> : undefined} />
    return <Result status="404" title={t('sites.notFound.title')} subTitle={t('sites.notFound.hint')} extra={<Link to="/sites">{t('sites.start.title')}</Link>} />
  }
  const site = lookup.data?.site
  if (!site) return null
  if (site.isPersonal)
    return (
      <SiteChrome site={site}>
        <Routes>
          <Route path="lists/:listId" element={<ListRoute site={site} />} />
          <Route path="lists/:listId/settings" element={<ListRoute site={site} settings />} />
          <Route path="*" element={<Navigate to="/lists" replace />} />
        </Routes>
      </SiteChrome>
    )
  return (
    <SiteChrome site={site}>
      <Routes>
        <Route index element={site.homePageId ? <PageScreen site={site} pageId={site.homePageId} /> : <SiteHome site={site} />} />
        <Route path="pages" element={<SitePagesView site={site} />} />
        <Route path="pages/:pageKey" element={<PageRoute site={site} />} />
        <Route path="contents" element={<SiteContentsView site={site} />} />
        <Route path="lib/:libraryId" element={<SiteLibraryView site={site} />} />
        <Route path="news" element={<NewsScreen site={site} />} />
        <Route path="news/new" element={<NewsScreen site={site} create />} />
        <Route path="lists/:listId" element={<ListRoute site={site} />} />
        <Route path="lists/:listId/settings" element={<ListRoute site={site} settings />} />
        <Route path="analytics" element={site.rights.viewAnalytics ? <SiteAnalyticsScreen site={site} /> : <Navigate to=".." replace />} />
        <Route path="settings" element={site.rights.manage || site.rights.design || site.rights.administer ? <SiteSettings site={site} /> : <Navigate to=".." replace />} />
        <Route path="*" element={<Row><Col span={24}><Result status="404" title={t('sites.notFound.title')} /></Col></Row>} />
      </Routes>
    </SiteChrome>
  )
}

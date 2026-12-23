import { lazy, Suspense, useMemo, useState, type ReactNode } from 'react'
import {
  Alert,
  Avatar,
  Breadcrumb,
  Button,
  Drawer,
  Dropdown,
  Grid,
  Input,
  Layout,
  Menu,
  Space,
  Typography,
  type MenuProps,
} from 'antd'
import {
  AppstoreOutlined,
  SearchOutlined,
  CustomerServiceOutlined,
  FileDoneOutlined,
  FolderAddOutlined,
  FolderOutlined,
  HomeOutlined,
  DesktopOutlined,
  DownloadOutlined,
  LogoutOutlined,
  MessageOutlined,
  MenuFoldOutlined,
  MenuOutlined,
  MenuUnfoldOutlined,
  PlusOutlined,
  PushpinOutlined,
  QuestionCircleOutlined,
  TeamOutlined,
  TranslationOutlined,
  BgColorsOutlined,
  CheckOutlined,
  UploadOutlined,
  UserOutlined,
} from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom'
import FeedbackModal from '@/components/FeedbackModal'
import IdleLogout from '@/components/IdleLogout'
import NotificationBell from '@/components/NotificationBell'
import AppLauncher from '@/components/AppLauncher'
import { AppBarButton } from '@/features/sites/GlobalNavigation'
import AlertsMenuLabel from '@/features/ops/AlertsMenuLabel'
import AnnouncementBanner from '@/features/ops/AnnouncementBanner'
import OrgMessages from '@/features/ops/OrgMessages'
import PageLoading from '@/components/PageLoading'
import StorageUsage from '@/components/StorageUsage'
import { useMyWorkspaces } from '@/features/drive/hooks'
import { useEntitlements } from '@/features/sites/hooks'
import { rememberLanguage, type AppLanguage } from '@/i18n'
import { useAppearance, type Appearance } from '@/stores/appearance'
import DriveGlobalHost from '@/features/drive/upload/DriveGlobalHost'
import { useOfficeHeaderMenu } from '@/features/office/useOfficeNewMenu'
import { useUploadLauncher } from '@/features/drive/upload/useUploadLauncher'
import { getPlatformInfo } from '@/api/system'
import { listQuickAccess, QUICK_ACCESS_KEY } from '@/api/drive'
import { useBranding } from '@/hooks/useLookups'
import { useLogout } from '@/hooks/useLogout'
import { useAuthStore } from '@/stores/auth'
import {
  ADMIN_MENU_KEY,
  AdminGroupIcon,
  adminNav,
  GUEST_NAV,
  mainNav,
  matchNavPath,
  routeLabels,
  WORKSPACES_MENU_KEY,
} from './navigation'

/** Loaded when opened: the articles are of no use to a screen that never asks for them. */
const HelpPanel = lazy(() => import('@/features/help/HelpPanel'))

const { Header, Sider, Content } = Layout

const SIDER_WIDTH = 256
const SIDER_COLLAPSED_WIDTH = 72

interface SiderContentProps {
  collapsed: boolean
  items: MenuProps['items']
  selectedKey?: string
  defaultOpenKeys: string[]
  onNavigate: (path: string) => void
}

/** Menu keys of Quick access: the same pages as the group menu, under keys of their own (a menu key must be unique). */
const QUICK_ACCESS_PREFIX = 'qa:'

function SiderContent({ collapsed, items, selectedKey, defaultOpenKeys, onNavigate }: SiderContentProps) {
  return (
    <div className="bd-sider-inner">
      <Menu
        mode="inline"
        className="bd-sider-menu"
        items={items}
        selectedKeys={selectedKey ? [selectedKey, QUICK_ACCESS_PREFIX + selectedKey] : []}
        defaultOpenKeys={defaultOpenKeys}
        inlineCollapsed={collapsed}
        onClick={({ key }) => onNavigate(key)}
      />
      <div className={collapsed ? 'bd-sider-storage bd-sider-storage-compact' : 'bd-sider-storage'}>
        <StorageUsage compact={collapsed} />
      </div>
    </div>
  )
}

export default function MainLayout() {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const { pathname } = useLocation()
  const screens = Grid.useBreakpoint()
  // useBreakpoint is empty on first render; treat "unknown" as desktop to avoid a drawer flash.
  const isMobile = screens.md === false
  // Below 992 px the header buttons drop their labels and below 1200 px the person's name, so the header never runs wider than the window.
  const compactActions = screens.lg === false
  const showUserName = screens.xl !== false

  const [collapsed, setCollapsed] = useState(false)
  const [drawerOpen, setDrawerOpen] = useState(false)
  const [feedbackOpen, setFeedbackOpen] = useState(false)
  const [helpOpen, setHelpOpen] = useState(false)

  const user = useAuthStore((s) => s.user)
  const logout = useLogout()
  const branding = useBranding()
  const appName = branding.data?.appName || t('common.appName')

  const workspaces = useMyWorkspaces()
  const entitlements = useEntitlements()
  // Platform operators see the organisations page (step B8e); asked only of those who may see settings.
  const platform = useQuery({
    queryKey: ['platform', 'info'],
    queryFn: getPlatformInfo,
    enabled: (user?.permissions ?? []).includes('settings.view'),
    staleTime: 10 * 60_000,
  })
  // OneDrive's Quick access (OD-167): the groups the person pinned, under the main menu.
  const quickAccess = useQuery({ queryKey: QUICK_ACCESS_KEY, queryFn: listQuickAccess, enabled: !!user && !user.isGuest, staleTime: 5 * 60_000 })
  const { pickAndUpload, createFolder } = useUploadLauncher()
  const officeMenu = useOfficeHeaderMenu()

  const menuItems = useMemo<MenuProps['items']>(() => {
    const permissions = user?.permissions ?? []
    const toItem = (n: (typeof mainNav)[number]) => ({
      key: n.path,
      icon: <n.icon />,
      label: n.path === '/admin/alerts' ? <AlertsMenuLabel label={t(n.labelKey)} /> : t(n.labelKey),
    })
    const groups = (workspaces.data ?? []).filter((w) => w.type !== 'personal')
    const items: NonNullable<MenuProps['items']> = mainNav
      .filter((n) => !n.perm || permissions.includes(n.perm))
      .filter((n) => !user?.isGuest || GUEST_NAV.includes(n.path))
      .filter((n) => n.path !== '/sites' || entitlements.data?.sites === true)
      .map((n) =>
        n.path === '/workspaces'
          ? {
              key: WORKSPACES_MENU_KEY,
              icon: <n.icon />,
              label: t(n.labelKey),
              children: [
                { key: '/workspaces', icon: <AppstoreOutlined />, label: t('workspace.allGroups') },
                ...groups.map((w) => ({
                  key: `/workspaces/${w.id}`,
                  icon: <TeamOutlined />,
                  label: <span title={w.name}>{w.name}</span>,
                })),
              ],
            }
          : toItem(n),
      )
    const pinned = quickAccess.data ?? []
    if (pinned.length > 0)
      items.push({
        type: 'group',
        key: 'quick-access',
        label: t('drive.quickAccess.title'),
        children: pinned.map((p) => ({
          key: `${QUICK_ACCESS_PREFIX}/workspaces/${p.workspaceId}`,
          icon: <PushpinOutlined />,
          label: <span title={p.name}>{p.name}</span>,
        })),
      })
    const adminItems = adminNav
      .filter((n) => !n.perm || permissions.includes(n.perm))
      .filter((n) => n.path !== '/admin/tenants' || platform.data?.operator === true)
      .map(toItem)
    if (adminItems.length > 0) {
      items.push({ type: 'divider' })
      items.push({ key: ADMIN_MENU_KEY, icon: <AdminGroupIcon />, label: t('menu.admin'), children: adminItems })
    }
    return items
  }, [t, user, workspaces.data, entitlements.data, platform.data, quickAccess.data])

  const workspaceMatch = /^\/workspaces\/[^/]+/.exec(pathname)?.[0]
  const selectedKey = workspaceMatch ?? matchNavPath(pathname)
  const defaultOpenKeys = pathname.startsWith('/admin')
    ? [ADMIN_MENU_KEY]
    : pathname.startsWith('/workspaces')
      ? [WORKSPACES_MENU_KEY]
      : []

  const breadcrumbItems = useMemo(() => {
    const items: { key: string; title: ReactNode }[] = [
      {
        key: '/',
        title: (
          <Link to="/">
            <HomeOutlined /> {t('menu.home')}
          </Link>
        ),
      },
    ]
    const segments = pathname.split('/').filter(Boolean)
    segments.forEach((_, i) => {
      const path = `/${segments.slice(0, i + 1).join('/')}`
      const labelKey = routeLabels[path]
      if (!labelKey) return
      const isLast = i === segments.length - 1
      // '/admin' is a menu group, not a page: render it as plain text.
      const linkable = !isLast && path !== '/admin'
      items.push({ key: path, title: linkable ? <Link to={path}>{t(labelKey)}</Link> : t(labelKey) })
    })
    return items
  }, [pathname, t])

  const goTo = (path: string) => {
    navigate(path.startsWith(QUICK_ACCESS_PREFIX) ? path.slice(QUICK_ACCESS_PREFIX.length) : path)
    setDrawerOpen(false)
  }


  // Targets the folder shown by the current explorer, otherwise the personal root ("Tài liệu của tôi").
  const newMenu: MenuProps = {
    items: [
      { key: 'folder', icon: <FolderAddOutlined />, label: t('header.newFolder') },
      { type: 'divider' },
      { key: 'upload-files', icon: <UploadOutlined />, label: t('drive.uploadFiles') },
      { key: 'upload-folder', icon: <FolderOutlined />, label: t('drive.uploadFolder') },
      { type: 'divider' },
      ...officeMenu.items,
    ],
    onClick: ({ key }) => {
      if (officeMenu.handle(key)) return
      if (key === 'folder') createFolder()
      else void pickAndUpload(key === 'upload-folder')
    },
  }

  const appearance = useAppearance((s) => s.choice)
  const setAppearance = useAppearance((s) => s.setChoice)
  const userMenu: MenuProps = {
    items: [
      { key: '/profile', icon: <UserOutlined />, label: t('header.profile') },
      { key: '/devices', icon: <DesktopOutlined />, label: t('header.myDevices') },
      { key: '/desktop-app', icon: <DownloadOutlined />, label: t('header.desktopApp') },
      { key: 'help', icon: <QuestionCircleOutlined />, label: t('help.title') },
      { key: '/support', icon: <CustomerServiceOutlined />, label: t('header.support') },
      { key: 'feedback', icon: <MessageOutlined />, label: t('feedback.menu') },
      { key: '/reports', icon: <FileDoneOutlined />, label: t('ops.menu.reports') },
      {
        key: 'language',
        icon: <TranslationOutlined />,
        label: t('header.language'),
        children: [
          { key: 'lang:en', label: 'English' },
          { key: 'lang:vi', label: 'Tiếng Việt' },
        ],
      },
      {
        key: 'appearance',
        icon: <BgColorsOutlined />,
        label: t('header.appearance.title'),
        children: (['system', 'light', 'dark'] as const).map((a) => ({
          key: `look:${a}`,
          label: t(`header.appearance.${a}`),
          icon: appearance === a ? <CheckOutlined /> : <span className="bd-menu-icon-space" aria-hidden />,
        })),
      },
      { type: 'divider' },
      { key: 'logout', icon: <LogoutOutlined />, label: t('header.logout'), danger: true },
    ],
    onClick: ({ key }) => {
      if (key === 'logout') void logout()
      else if (key === 'feedback') setFeedbackOpen(true)
      else if (key === 'help') setHelpOpen(true)
      else if (key.startsWith('look:')) setAppearance(key.slice(5) as Appearance)
      else if (key.startsWith('lang:')) {
        const lang = key.slice(5) as AppLanguage
        rememberLanguage(lang)
        void i18n.changeLanguage(lang)
      } else navigate(key)
    },
  }

  const displayName = user?.fullName || user?.username || ''

  return (
    <Layout className="bd-root">
      <IdleLogout />
      <FeedbackModal open={feedbackOpen} onClose={() => setFeedbackOpen(false)} />
      {helpOpen && (
        <Suspense fallback={null}>
          <HelpPanel sites={entitlements.data?.sites === true} onClose={() => setHelpOpen(false)} onFeedback={() => setFeedbackOpen(true)} />
        </Suspense>
      )}
      <DriveGlobalHost />
      <Header className="bd-header">
        <Button
          type="text"
          className="no-print"
          aria-label={isMobile ? t('header.openMenu') : t('header.toggleSider')}
          icon={isMobile ? <MenuOutlined /> : collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />}
          onClick={() => (isMobile ? setDrawerOpen(true) : setCollapsed((c) => !c))}
        />
        <Link to="/" className="bd-logo">
          <img src={branding.data?.logoUrl || '/logo.svg'} alt="" width={32} height={32} style={{ objectFit: 'contain' }} />
          {!isMobile && (
            <span className="bd-logo-text" title={appName}>
              {appName}
            </span>
          )}
        </Link>
        {isMobile ? (
          <span className="bd-header-spacer" />
        ) : (
          <Input.Search
            className="bd-header-search"
            placeholder={t('header.searchPlaceholder')}
            aria-label={t('header.searchPlaceholder')}
            allowClear
            enterButton={<Button icon={<SearchOutlined aria-hidden />} aria-label={t('header.searchPlaceholder')} />}
            onSearch={(value) => {
              const q = value.trim()
              navigate(q ? `/search?q=${encodeURIComponent(q)}` : '/search')
            }}
          />
        )}
        <Space size={isMobile ? 2 : 8} className="bd-header-actions">
          {isMobile && (
            <Button type="text" icon={<SearchOutlined />} aria-label={t('header.searchPlaceholder')} onClick={() => navigate('/search')} />
          )}
          {/* On a phone uploading stays in the "New" menu: one button fewer in a 375 px header. */}
          {!isMobile && (
            <Button icon={<UploadOutlined />} aria-label={compactActions ? t('header.upload') : undefined} onClick={() => void pickAndUpload(false)}>
              {!compactActions && t('header.upload')}
            </Button>
          )}
          <Dropdown menu={newMenu} trigger={['click']}>
            <Button type="primary" icon={<PlusOutlined />} aria-label={compactActions ? t('header.new') : undefined}>
              {!compactActions && t('header.new')}
            </Button>
          </Dropdown>
          {entitlements.data?.sites && <AppBarButton />}
          <AppLauncher />
          <NotificationBell />
          {/* On a phone help is in the account menu: the header has no room left. */}
          {!isMobile && <Button type="text" icon={<QuestionCircleOutlined />} aria-label={t('help.title')} onClick={() => setHelpOpen(true)} />}
          <Dropdown menu={userMenu} trigger={['click']} placement="bottomRight">
            <Button type="text" className="bd-user-button" aria-label={showUserName ? undefined : displayName}>
              <Avatar size="small" style={{ backgroundColor: 'var(--bd-primary)' }} icon={<UserOutlined />} />
              {showUserName && (
                <Typography.Text ellipsis={{ tooltip: displayName }} className="bd-user-name">
                  {displayName}
                </Typography.Text>
              )}
            </Button>
          </Dropdown>
        </Space>
      </Header>

      <Layout>
        {isMobile ? (
          <Drawer
            placement="left"
            open={drawerOpen}
            onClose={() => setDrawerOpen(false)}
            size={SIDER_WIDTH + 16}
            title={appName}
            rootClassName="bd-sider-drawer"
            styles={{ body: { padding: 0 } }}
          >
            <SiderContent
              collapsed={false}
              items={menuItems}
              selectedKey={selectedKey}
              defaultOpenKeys={defaultOpenKeys}
              onNavigate={goTo}
            />
          </Drawer>
        ) : (
          <Sider
            className="bd-sider"
            width={SIDER_WIDTH}
            collapsedWidth={SIDER_COLLAPSED_WIDTH}
            collapsed={collapsed}
            trigger={null}
            theme="light"
          >
            <SiderContent
              collapsed={collapsed}
              items={menuItems}
              selectedKey={selectedKey}
              defaultOpenKeys={defaultOpenKeys}
              onNavigate={goTo}
            />
          </Sider>
        )}

        <Layout className="bd-main">
          <Breadcrumb className="bd-breadcrumb no-print" items={breadcrumbItems} />
          <Content className="bd-content">
            <AnnouncementBanner />
            {user && !user.isGuest && <OrgMessages />}
            {user?.webOnlyDevice && <Alert className="no-print" type="warning" showIcon banner title={t('auth.webOnlyDevice')} style={{ marginBottom: 12 }} />}
            <Suspense fallback={<PageLoading />}>
              <Outlet />
            </Suspense>
          </Content>
        </Layout>
      </Layout>
    </Layout>
  )
}

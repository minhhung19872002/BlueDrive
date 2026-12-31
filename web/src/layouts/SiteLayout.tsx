import { lazy, Suspense, useState } from 'react'
import { Alert, Avatar, Button, Drawer, Dropdown, Grid, Layout, Menu, Space, Typography, type MenuProps } from 'antd'
import {
  AppstoreOutlined,
  CloudOutlined,
  CodeOutlined,
  ControlOutlined,
  FileSearchOutlined,
  FormOutlined,
  HomeOutlined,
  LogoutOutlined,
  MenuOutlined,
  MessageOutlined,
  QuestionCircleOutlined,
  SearchOutlined,
  TableOutlined,
  TagsOutlined,
  UserOutlined,
} from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { driveUrl } from '@/api/identity'
import AppLauncher from '@/components/AppLauncher'
import FeedbackModal from '@/components/FeedbackModal'
import NpsSurvey from '@/components/NpsSurvey'
import IdleLogout from '@/components/IdleLogout'
import NotificationBell from '@/components/NotificationBell'
import PageLoading from '@/components/PageLoading'
import DriveGlobalHost from '@/features/drive/upload/DriveGlobalHost'
import AnnouncementBanner from '@/features/ops/AnnouncementBanner'
import OrgMessages from '@/features/ops/OrgMessages'
import SiteSearchBox from '@/features/search/SiteSearchBox'
import { AppBarButton } from '@/features/sites/GlobalNavigation'
import { useEntitlements } from '@/features/sites/hooks'
import { useLogout } from '@/hooks/useLogout'
import { useAuthStore } from '@/stores/auth'
import { useDisplayMenu } from './useDisplayMenu'

const HelpPanel = lazy(() => import('@/features/help/HelpPanel'))

const { Header, Content } = Layout

/** The screens of BlueSite itself; everything else at its address is inside a site. */
function useMenu(): NonNullable<MenuProps['items']> {
  const { t } = useTranslation()
  const isGuest = useAuthStore((s) => s.user?.isGuest)
  const administrator = useEntitlements().data?.canAdministerSites === true
  const items: NonNullable<MenuProps['items']> = [{ key: '/', icon: <HomeOutlined />, label: t('menu.home') }]
  if (!isGuest)
    items.push(
      { key: '/lists', icon: <TableOutlined />, label: t('siteApp.lists') },
      { key: '/sites/requests', icon: <FormOutlined />, label: t('siteApp.requests') },
      {
        key: 'manage',
        icon: <ControlOutlined />,
        label: t('siteApp.manage'),
        children: [
          { key: '/sites/admin/term-store', icon: <TagsOutlined />, label: t('taxonomy.title') },
          { key: '/sites/developer', icon: <CodeOutlined />, label: t('siteAdmin.developer.title') },
          ...(administrator
            ? [
                { key: '/sites/admin/sites', icon: <AppstoreOutlined />, label: t('siteAdmin.title') },
                { key: '/sites/admin/requests', icon: <FormOutlined />, label: t('sites.requests.pendingTitle') },
                { key: '/sites/admin/content-types', icon: <TableOutlined />, label: t('taxonomy.contentTypes') },
                { key: '/sites/admin/search', icon: <FileSearchOutlined />, label: t('siteSearch.admin.open') },
              ]
            : []),
        ],
      },
    )
  return items
}

/** BlueSite at its own address: its name, its menu, its search. BlueDrive's folders and menus are at BlueDrive's address. */
export default function SiteLayout() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const { pathname } = useLocation()
  const screens = Grid.useBreakpoint()
  const wide = screens.lg !== false
  const isMobile = screens.md === false
  const showUserName = screens.xl !== false
  const [menuOpen, setMenuOpen] = useState(false)
  const [feedbackOpen, setFeedbackOpen] = useState(false)
  const [helpOpen, setHelpOpen] = useState(false)
  const user = useAuthStore((s) => s.user)
  const logout = useLogout()
  const display = useDisplayMenu()
  const items = useMenu()
  const selected = pathname === '/sites' ? '/' : pathname
  const go = (path: string) => {
    navigate(path)
    setMenuOpen(false)
  }

  const userMenu: MenuProps = {
    items: [
      { key: 'help', icon: <QuestionCircleOutlined />, label: t('help.title') },
      { key: 'feedback', icon: <MessageOutlined />, label: t('feedback.menu') },
      ...display.items,
      { type: 'divider' },
      { key: 'logout', icon: <LogoutOutlined />, label: t('header.logout'), danger: true },
    ],
    onClick: ({ key }) => {
      if (display.handle(key)) return
      if (key === 'logout') void logout()
      else if (key === 'feedback') setFeedbackOpen(true)
      else if (key === 'help') setHelpOpen(true)
    },
  }
  const displayName = user?.fullName || user?.username || ''

  return (
    <Layout className="bd-root">
      <IdleLogout />
      <FeedbackModal open={feedbackOpen} onClose={() => setFeedbackOpen(false)} />
      {user && !user.isGuest && <NpsSurvey userId={user.id} />}
      {helpOpen && (
        <Suspense fallback={null}>
          <HelpPanel sites onClose={() => setHelpOpen(false)} onFeedback={() => setFeedbackOpen(true)} />
        </Suspense>
      )}
      <DriveGlobalHost />
      <Header className="bd-header bs-app-header">
        {!wide && <Button type="text" className="no-print" aria-label={t('header.openMenu')} icon={<MenuOutlined />} onClick={() => setMenuOpen(true)} />}
        <Link to="/" className="bd-logo">
          <img src="/bluesite.svg" alt="" width={32} height={32} />
          <span className="bd-logo-text">BlueSite</span>
        </Link>
        {wide && (
          <nav className="bs-app-menu" aria-label={t('siteApp.menu')}>
            <Menu mode="horizontal" items={items} selectedKeys={[selected]} onClick={({ key }) => go(key)} />
          </nav>
        )}
        {isMobile ? <span className="bd-header-spacer" /> : <SiteSearchBox className="bs-app-search" />}
        <Space size={isMobile ? 0 : 4} className="bd-header-actions">
          {isMobile && <Button type="text" icon={<SearchOutlined />} aria-label={t('siteSearch.title')} onClick={() => navigate('/sites/search')} />}
          <AppBarButton />
          {!isMobile && <Button type="text" icon={<CloudOutlined aria-hidden />} href={driveUrl()} title={t('siteApp.toDrive')} aria-label={t('siteApp.toDrive')} />}
          <AppLauncher />
          <NotificationBell />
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
      <Drawer placement="left" open={menuOpen} onClose={() => setMenuOpen(false)} size={272} title="BlueSite" rootClassName="bd-sider-drawer" styles={{ body: { padding: 0 } }}>
        <Menu mode="inline" items={items} selectedKeys={[selected]} defaultOpenKeys={['manage']} onClick={({ key }) => go(key)} />
        <Button type="link" icon={<CloudOutlined aria-hidden />} href={driveUrl()} style={{ margin: 12 }}>
          {t('siteApp.toDrive')}
        </Button>
      </Drawer>
      <Layout className="bd-main">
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
  )
}

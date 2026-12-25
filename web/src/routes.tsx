import { lazy, Suspense, type ComponentType, type LazyExoticComponent } from 'react'
import { Navigate, Route, Routes } from 'react-router-dom'
import { hostKind } from '@/api/identity'
import DesktopToBlueId from '@/components/DesktopToBlueId'
import { ToDrive, ToSites } from '@/components/OtherAddress'
import PageLoading from '@/components/PageLoading'
import RequireAuth from '@/components/RequireAuth'
import AppShell from '@/layouts/AppShell'

const PrintOrganizationsPage = lazy(() => import('@/pages/print/PrintOrganizationsPage'))
const PrintUsersPage = lazy(() => import('@/pages/print/PrintUsersPage'))
const PrintAuditLogsPage = lazy(() => import('@/pages/print/PrintAuditLogsPage'))
const PrintStorageStatsPage = lazy(() => import('@/pages/print/PrintStorageStatsPage'))
const PrintAlertsPage = lazy(() => import('@/pages/print/PrintAlertsPage'))
const NotFoundPage = lazy(() => import('@/pages/NotFoundPage'))
const PickerPage = lazy(() => import('@/pages/picker/PickerPage'))
const PickerSession = lazy(() => import('@/pages/picker/PickerSession'))
const SignInFailedPage = lazy(() => import('@/pages/auth/SignInFailedPage'))
const SignedInPage = lazy(() => import('@/pages/auth/SignedInPage'))
const BlueOfficePage = lazy(() => import('@/pages/drive/BlueOfficePage'))
const PublicSharePage = lazy(() => import('@/pages/public/PublicSharePage'))
const FileRequestPage = lazy(() => import('@/pages/public/FileRequestPage'))
const UnknownAddressPage = lazy(() => import('@/pages/sites/UnknownAddressPage'))
const OoDesktopEntryPage = lazy(() => import('@/pages/office/OoDesktopPages').then((m) => ({ default: m.OoDesktopEntryPage })))
const OoDesktopLogoutPage = lazy(() => import('@/pages/office/OoDesktopPages').then((m) => ({ default: m.OoDesktopLogoutPage })))

interface AppRoute {
  path: string
  Component: LazyExoticComponent<ComponentType>
  /** Permission code required to open the page. */
  perm?: string
}

/** Routes rendered inside MainLayout (authenticated). Paths are relative to "/". */
const layoutRoutes: AppRoute[] = [
  { path: 'my-drive', Component: lazy(() => import('@/pages/drive/MyDrivePage')) },
  { path: 'vault', Component: lazy(() => import('@/pages/drive/VaultPage')) },
  { path: 'shared', Component: lazy(() => import('@/pages/drive/SharedPage')) },
  { path: 'shared-by-me', Component: lazy(() => import('@/pages/drive/SharedByMePage')) },
  { path: 'people', Component: lazy(() => import('@/pages/drive/PeoplePage')) },
  { path: 'storage', Component: lazy(() => import('@/pages/drive/StoragePage')) },
  { path: 'recent', Component: lazy(() => import('@/pages/drive/RecentPage')) },
  { path: 'photos', Component: lazy(() => import('@/pages/drive/PhotosPage')) },
  { path: 'photos/albums', Component: lazy(() => import('@/pages/drive/PhotoAlbumsPage')) },
  { path: 'photos/albums/:id', Component: lazy(() => import('@/pages/drive/PhotoAlbumPage')) },
  { path: 'starred', Component: lazy(() => import('@/pages/drive/StarredPage')) },
  { path: 'restore', Component: lazy(() => import('@/pages/drive/RestorePage')) },
  { path: 'trash', Component: lazy(() => import('@/pages/drive/TrashPage')) },
  { path: 'workspaces', Component: lazy(() => import('@/pages/workspaces/WorkspacesPage')) },
  { path: 'workspaces/:id', Component: lazy(() => import('@/pages/workspaces/WorkspaceDetailPage')) },
  { path: 'files/:id', Component: lazy(() => import('@/pages/drive/FileViewerPage')) },
  { path: 'files/:id/edit', Component: lazy(() => import('@/pages/drive/OfficeEditorPage')) },
  { path: 'ownership', Component: lazy(() => import('@/pages/drive/OwnershipPage')) },
  { path: 'ownership/:id', Component: lazy(() => import('@/pages/drive/OwnershipPage')) },
  { path: 'request-access/:id', Component: lazy(() => import('@/pages/drive/RequestAccessPage')) },
  { path: 'renew/:kind/:id', Component: lazy(() => import('@/pages/drive/RenewPage')) },
  { path: 'access-requests', Component: lazy(() => import('@/pages/drive/AccessRequestsPage')) },
  { path: 'approvals', perm: 'doc.approve', Component: lazy(() => import('@/pages/drive/ApprovalsPage')) },
  { path: 'search', Component: lazy(() => import('@/pages/search/SearchPage')) },
  // BlueSite (licensed: the API answers 404 without the licence, the menu hides the entry).
  { path: 'sites', Component: lazy(() => import('@/pages/sites/SitesStartPage')) },
  { path: 'lists', Component: lazy(() => import('@/pages/lists/MyListsPage')) },
  { path: 'sites/requests', Component: lazy(() => import('@/pages/sites/SiteRequestsPage').then((m) => ({ default: () => <m.default pending={false} /> }))) },
  {
    path: 'sites/admin/requests',
    perm: 'site.admin',
    Component: lazy(() => import('@/pages/sites/SiteRequestsPage').then((m) => ({ default: () => <m.default pending /> }))),
  },
  { path: 'sites/search', Component: lazy(() => import('@/features/search/SearchScreen')) },
  { path: 'sites/developer', Component: lazy(() => import('@/features/siteAdmin/DeveloperScreen')) },
  { path: 'sites/admin/sites', perm: 'site.admin', Component: lazy(() => import('@/features/siteAdmin/SiteAdminCenter')) },
  { path: 'sites/admin/search', perm: 'site.admin', Component: lazy(() => import('@/features/search/SearchAdminScreen')) },
  { path: 'sites/:alias/*', Component: lazy(() => import('@/pages/sites/SitePage')) },
  { path: 'forms/:token', Component: lazy(() => import('@/pages/sites/ListFormPage')) },
  { path: 'sites/admin/term-store', Component: lazy(() => import('@/features/lists/TermStoreScreen')) },
  { path: 'sites/admin/content-types', Component: lazy(() => import('@/features/lists/ContentTypesScreen')) },
  { path: 'profile', Component: lazy(() => import('@/pages/account/ProfilePage')) },
  { path: 'devices', Component: lazy(() => import('@/pages/account/MyDevicesPage')) },
  { path: 'desktop-app', Component: lazy(() => import('@/pages/account/DesktopAppPage')) },
  { path: 'support', Component: lazy(() => import('@/pages/account/SupportPage')) },
  { path: 'reports', Component: lazy(() => import('@/pages/ops/ReportsPage')) },

  { path: 'admin/dashboard', perm: 'dashboard.view', Component: lazy(() => import('@/pages/admin/AdminDashboardPage')) },
  { path: 'admin/organizations', perm: 'org.view', Component: lazy(() => import('@/pages/admin/organizations/OrganizationsPage')) },
  { path: 'admin/access-levels', perm: 'role.view', Component: lazy(() => import('@/pages/admin/AccessLevelsPage')) },
  { path: 'admin/access-reports', Component: lazy(() => import('@/pages/admin/AccessReportsPage')) },
  { path: 'admin/offboarding', perm: 'user.admin', Component: lazy(() => import('@/pages/admin/OffboardingPage')) },
  { path: 'admin/emergency-access', perm: 'emergency.admin', Component: lazy(() => import('@/pages/admin/EmergencyAccessPage')) },
  { path: 'admin/retention', perm: 'retention.view', Component: lazy(() => import('@/pages/admin/RetentionPage')) },
  { path: 'admin/ediscovery', perm: 'ediscovery.admin', Component: lazy(() => import('@/pages/admin/EdiscoveryPage')) },
  { path: 'admin/ediscovery/:id', perm: 'ediscovery.admin', Component: lazy(() => import('@/pages/admin/EdiscoveryCasePage')) },
  { path: 'admin/labels', perm: 'settings.view', Component: lazy(() => import('@/pages/admin/LabelsPage')) },
  { path: 'admin/migration', perm: 'workspace.admin', Component: lazy(() => import('@/pages/admin/CloudMigrationPage')) },
  { path: 'admin/space-trash', perm: 'workspace.admin', Component: lazy(() => import('@/pages/admin/SpaceTrashPage')) },
  { path: 'admin/guests', perm: 'user.view', Component: lazy(() => import('@/pages/admin/GuestsPage')) },
  { path: 'admin/users', perm: 'user.view', Component: lazy(() => import('@/pages/admin/users/UsersPage')) },
  { path: 'admin/user-groups', perm: 'usergroup.view', Component: lazy(() => import('@/pages/admin/userGroups/UserGroupsPage')) },
  { path: 'admin/roles', perm: 'role.view', Component: lazy(() => import('@/pages/admin/roles/RolesPage')) },
  {
    path: 'admin/permission-matrix',
    perm: 'role.view',
    Component: lazy(() => import('@/pages/admin/PermissionMatrixPage')),
  },
  { path: 'admin/catalogs', perm: 'catalog.view', Component: lazy(() => import('@/pages/admin/catalogs/CatalogsPage')) },
  {
    path: 'admin/workspaces',
    perm: 'workspace.admin',
    Component: lazy(() => import('@/pages/admin/AdminWorkspacesPage')),
  },
  { path: 'admin/audit-logs', perm: 'audit.view', Component: lazy(() => import('@/pages/admin/AuditLogsPage')) },
  { path: 'admin/storage-stats', perm: 'stats.view', Component: lazy(() => import('@/pages/admin/StorageStatsPage')) },
  { path: 'admin/alerts', perm: 'alert.view', Component: lazy(() => import('@/pages/admin/AlertsPage')) },
  { path: 'admin/devices', perm: 'device.view', Component: lazy(() => import('@/pages/admin/AdminDevicesPage')) },
  { path: 'admin/backups', perm: 'backup.view', Component: lazy(() => import('@/pages/admin/BackupsPage')) },
  { path: 'admin/tickets', perm: 'ticket.view', Component: lazy(() => import('@/pages/admin/TicketsPage')) },
  { path: 'admin/change-logs', perm: 'changelog.view', Component: lazy(() => import('@/pages/admin/ChangeLogsPage')) },
  { path: 'admin/incidents', perm: 'incident.view', Component: lazy(() => import('@/pages/admin/IncidentsPage')) },
  { path: 'admin/announcements', perm: 'announcement.view', Component: lazy(() => import('@/pages/admin/AnnouncementsPage')) },
  { path: 'admin/system-status', perm: 'settings.view', Component: lazy(() => import('@/pages/admin/SystemStatusPage')) },
  { path: 'admin/settings', perm: 'settings.view', Component: lazy(() => import('@/pages/admin/SettingsPage')) },
  { path: 'admin/tenants', perm: 'settings.view', Component: lazy(() => import('@/pages/admin/TenantsPage')) },
]

const HomePage = lazy(() => import('@/pages/HomePage'))
const SitesStartPage = lazy(() => import('@/pages/sites/SitesStartPage'))

/** BlueSite's screens: at its own address when it has one. */
const isSiteRoute = (path: string) => /^(sites|lists|forms)(\/|$)/.test(path)
/** Shown at both addresses: a document opened from a site stays in BlueSite (editing it is BlueDrive's). */
const isSharedRoute = (path: string) => path === 'files/:id'

function layoutRoute({ path, Component, perm }: AppRoute) {
  const page = isSiteRoute(path) && hostKind() === 'drive' ? <ToSites><Component /></ToSites> : <Component />
  return <Route key={path} path={path} element={perm ? <RequireAuth perm={perm}>{page}</RequireAuth> : page} />
}

/** BlueSite at the organisation's own address: its own shell and home page; BlueDrive's screens open at BlueDrive's address. */
function SiteRoutes() {
  return (
    <Suspense fallback={<PageLoading />}>
      <Routes>
        <Route path="/login" element={<SignInFailedPage />} />
        <Route path="/auth/done" element={<SignedInPage />} />
        <Route path="/" element={<RequireAuth><AppShell sites /></RequireAuth>}>
          <Route index element={<SitesStartPage />} />
          {layoutRoutes.filter((r) => isSiteRoute(r.path) || isSharedRoute(r.path)).map(layoutRoute)}
          <Route path="*" element={<NotFoundPage />} />
        </Route>
        {/* Public links and BlueDrive's screens: no sign-in here first, BlueDrive asks for its own. */}
        {['s/*', 'embed/*', 'r/*', 'picker', 'print/*', 'admin/*', 'oo-desktop/*', 'files/:id/office', 'reports', 'support', 'profile', 'devices', 'desktop-app']
          .concat(layoutRoutes.map((r) => r.path).filter((p) => !isSiteRoute(p) && !isSharedRoute(p) && !/^(admin\/|reports$|support$|profile$|devices$|desktop-app$)/.test(p)))
          .map((path) => <Route key={path} path={`/${path}`} element={<ToDrive />} />)}
      </Routes>
    </Suspense>
  )
}

export default function AppRoutes() {
  const kind = hostKind()
  if (kind === 'site') return <SiteRoutes />
  // The common address only signs in (main.tsx sends the browser on); what is left to show there is why that failed.
  if (kind !== 'drive') return <Suspense fallback={<PageLoading />}>{kind === 'root' ? <SignInFailedPage /> : <UnknownAddressPage />}</Suspense>
  return (
    <Suspense fallback={<PageLoading />}>
      <Routes>
        {/* Where the server sends a sign-in that failed (?error=code). */}
        <Route path="/login" element={<SignInFailedPage />} />
        {/* Public share links: anonymous, outside the authenticated layout. */}
        <Route path="/s/:token" element={<PublicSharePage />} />
        <Route path="/embed/:token" element={<PublicSharePage embedded />} />
        <Route path="/r/:token" element={<FileRequestPage />} />
        {/* ONLYOFFICE Desktop Editors provider: entry page (signed in), logout. */}
        <Route
          path="/oo-desktop"
          element={
            <RequireAuth>
              <OoDesktopEntryPage />
            </RequireAuth>
          }
        />
        <Route path="/oo-desktop/logout" element={<OoDesktopLogoutPage />} />
        {/* BlueDrive Desktop sign-in: on to BlueID through the server (step B4). */}
        <Route path="/connect/authorize" element={<DesktopToBlueId />} />
        {/* The file picker other Blue products open in a popup (BlueMail D2). */}
        {/* Signs in through a window of its own (BlueID's COOP would cut the popup from its opener); /auth/done ends that sign-in. */}
        <Route path="/picker" element={<PickerSession><PickerPage /></PickerSession>} />
        <Route path="/auth/done" element={<SignedInPage />} />
        {/* BlueOffice (WOPI): the editor in a full-page iframe. */}
        <Route path="/files/:id/office" element={<RequireAuth><BlueOfficePage /></RequireAuth>} />
        <Route
          path="/print/organizations"
          element={
            <RequireAuth perm="org.view">
              <PrintOrganizationsPage />
            </RequireAuth>
          }
        />
        <Route
          path="/print/users"
          element={
            <RequireAuth perm="user.view">
              <PrintUsersPage />
            </RequireAuth>
          }
        />
        <Route path="/print/audit-logs" element={<RequireAuth perm="audit.view"><PrintAuditLogsPage /></RequireAuth>} />
        <Route path="/print/storage-stats" element={<RequireAuth perm="stats.view"><PrintStorageStatsPage /></RequireAuth>} />
        <Route path="/print/alerts" element={<RequireAuth perm="alert.view"><PrintAlertsPage /></RequireAuth>} />
        <Route
          path="/"
          element={
            <RequireAuth>
              <AppShell />
            </RequireAuth>
          }
        >
          <Route index element={<HomePage />} />
          <Route path="admin" element={<Navigate to="/admin/dashboard" replace />} />
          {layoutRoutes.map(layoutRoute)}
          <Route path="*" element={<NotFoundPage />} />
        </Route>
      </Routes>
    </Suspense>
  )
}

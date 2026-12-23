import { useState } from 'react'
import { App, Button, Space, Tabs, Tag, Typography } from 'antd'
import { BarChartOutlined, EditOutlined, FolderOutlined, HistoryOutlined, HomeOutlined, LockOutlined, SafetyOutlined, ShareAltOutlined, TableOutlined, TeamOutlined, UnlockOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Navigate, useParams, useSearchParams } from 'react-router-dom'
import { qk } from '@/api/queryKeys'
import { getWorkspace, setWorkspaceLock } from '@/api/workspaces'
import PageHeader from '@/components/PageHeader'
import FileExplorer from '@/features/drive/explorer/FileExplorer'
import { useFolderSearchParam } from '@/features/drive/useFolderSearchParam'
import { useVault } from '@/features/drive/vault/useVault'
import { useOfficeNewExtensions } from '@/features/office/useOfficeNewMenu'
import WorkspaceActivityTab from '@/features/workspaces/WorkspaceActivityTab'
import LibraryViewTab from '@/features/libraries/LibraryViewTab'
import WorkspaceHomeTab from '@/features/workspaces/WorkspaceHomeTab'
import WorkspacePermissionsTab from '@/features/workspaces/WorkspacePermissionsTab'
import WorkspaceSettingsTab from '@/features/workspaces/WorkspaceSettingsTab'
import WorkspaceSummaryTab from '@/features/workspaces/WorkspaceSummaryTab'
import { ROLE_COLORS } from '@/features/workspaces/roles'
import WorkspaceFormModal from '@/features/workspaces/WorkspaceFormModal'
import WorkspaceMembersDrawer from '@/features/workspaces/WorkspaceMembersDrawer'
import WorkspaceUsage from '@/features/workspaces/WorkspaceUsage'
import { useApiMutation } from '@/hooks/useApiMutation'
import { useCan } from '@/hooks/usePermissions'
import { useAuthStore } from '@/stores/auth'

/** A link made from a workspace id may name the Personal Vault (OD-013), which has a page of its own. */
export default function WorkspaceDetailPage() {
  const { id } = useParams<{ id: string }>()
  const [folderId] = useFolderSearchParam()
  const vault = useVault()
  if (id && vault.data?.workspaceId === id) return <Navigate to={folderId ? `/vault?folder=${folderId}` : '/vault'} replace />
  return <WorkspaceDetail />
}

/** Group / organization workspace (#28–38): header with members & lock, then the shared FileExplorer. */
function WorkspaceDetail() {
  const { id = '' } = useParams<{ id: string }>()
  const { t } = useTranslation()
  const { modal } = App.useApp()
  const can = useCan()
  const [folderId, setFolderId] = useFolderSearchParam()
  const [membersOpen, setMembersOpen] = useState(false)
  const [editing, setEditing] = useState(false)
  const officeItems = useOfficeNewExtensions()
  const [search, setSearch] = useSearchParams()
  const tabParam = search.get('tab')
  const tab = tabParam && ['home', 'library', 'summary', 'activity', 'sharing', 'permissions'].includes(tabParam) ? tabParam : 'files'
  // A user who only received a shared folder may not read the workspace itself: the explorer still works.
  const ws = useQuery({ queryKey: qk.workspace(id), queryFn: () => getWorkspace(id), retry: 0, enabled: !!id })
  const w = ws.data
  const me = useAuthStore((s) => s.user?.id)
  // Same rule as the API: owner or admin, or a manager whose role has workspace.edit.
  const isManager =
    can('workspace.admin') || (!!w && w.ownerId === me) || ((w?.myRole === 'owner' || w?.myRole === 'manager') && can('workspace.edit'))

  const lock = useApiMutation((locked: boolean) => setWorkspaceLock(id, locked), {
    successMessage: (_, locked) => (locked ? t('workspace.lockedDone') : t('workspace.unlockedDone')),
    invalidate: [qk.workspaces, qk.drive],
  })
  const toggleLock = () =>
    modal.confirm({
      title: w?.isLocked ? t('workspace.unlockTitle') : t('workspace.lockTitle'),
      content: w?.isLocked ? t('workspace.unlockConfirm', { name: w?.name }) : t('workspace.lockConfirm', { name: w?.name }),
      okText: t('common.confirm'),
      cancelText: t('common.cancel'),
      onOk: () => lock.mutateAsync(!w?.isLocked).catch(() => undefined),
    })

  const header = (
    <PageHeader
      title={
        <Space wrap size={8}>
          <span>{w?.name ?? t('menu.workspaces')}</span>
          {w && <Tag>{t(`workspace.types.${w.type}`)}</Tag>}
          {w?.myRole && <Tag color={ROLE_COLORS[w.myRole]}>{t(`workspace.roles.${w.myRole}`)}</Tag>}
          {w?.isLocked && (
            <Tag icon={<LockOutlined />} color="red">
              {t('workspace.locked')}
            </Tag>
          )}
        </Space>
      }
      description={
        w && (
          <Space orientation="vertical" size={4} style={{ maxWidth: 420, width: '100%' }}>
            {w.description && <Typography.Text type="secondary">{w.description}</Typography.Text>}
            <WorkspaceUsage used={w.usedBytes} quota={w.quotaBytes} />
          </Space>
        )
      }
      extra={
        w &&
        w.type !== 'personal' && (
          <Space wrap>
            {/* Members and people's access: only who administers the group. */}
            {isManager && (
              <Button icon={<TeamOutlined />} onClick={() => setMembersOpen(true)}>
                {t('workspace.members', { count: w.memberCount })}
              </Button>
            )}
            {isManager && (
              <Button icon={<EditOutlined />} onClick={() => setEditing(true)}>
                {t('common.edit')}
              </Button>
            )}
            {isManager && (
              <Button icon={w.isLocked ? <UnlockOutlined /> : <LockOutlined />} onClick={toggleLock} loading={lock.isPending}>
                {w.isLocked ? t('workspace.unlock') : t('workspace.lock')}
              </Button>
            )}
          </Space>
        )
      }
    />
  )

  const explorer = (
    <FileExplorer
      workspaceId={id}
      folderId={folderId}
      onFolderChange={setFolderId}
      header={w && w.type !== 'personal' ? undefined : header}
      extraNewMenuItems={officeItems}
    />
  )

  return (
    <>
      {w && w.type !== 'personal' ? (
        <>
          {header}
          <Tabs
            activeKey={tab}
            onChange={(k) =>
              setSearch(
                (prev) => {
                  const next = new URLSearchParams(prev)
                  if (k === 'files') next.delete('tab')
                  else next.set('tab', k)
                  return next
                },
                { replace: true },
              )
            }
            items={[
              { key: 'home', label: <span><HomeOutlined /> {t('spaceHome.tab')}</span> },
              { key: 'files', label: <span><FolderOutlined /> {t('collab.workspaceTabs.files')}</span> },
              // Library views, summary per member, editing history, settings and permissions: who administers the group.
              ...(isManager
                ? [
                    { key: 'library', label: <span><TableOutlined /> {t('library.tab')}</span> },
                    { key: 'summary', label: <span><BarChartOutlined /> {t('collab.workspaceTabs.summary')}</span> },
                    { key: 'activity', label: <span><HistoryOutlined /> {t('collab.workspaceTabs.activity')}</span> },
                    { key: 'sharing', label: <span><ShareAltOutlined /> {t('spaceSettings.tab')}</span> },
                    { key: 'permissions', label: <span><SafetyOutlined /> {t('spacePermissions.tab')}</span> },
                  ]
                : []),
            ]}
          />
          {tab === 'files' && explorer}
          {tab === 'summary' && isManager && <WorkspaceSummaryTab workspaceId={id} />}
          {tab === 'activity' && isManager && <WorkspaceActivityTab workspaceId={id} />}
          {tab === 'home' && <WorkspaceHomeTab workspaceId={id} />}
          {tab === 'library' && isManager && <LibraryViewTab workspaceId={id} />}
          {tab === 'permissions' && isManager && <WorkspacePermissionsTab workspaceId={id} />}
          {tab === 'sharing' && isManager && w && <WorkspaceSettingsTab workspaceId={id} name={w.name} />}
        </>
      ) : (
        explorer
      )}
      {w && isManager && <WorkspaceMembersDrawer workspace={w} open={membersOpen} onClose={() => setMembersOpen(false)} />}
      {editing && w && <WorkspaceFormModal workspace={w} onClose={() => setEditing(false)} />}
    </>
  )
}

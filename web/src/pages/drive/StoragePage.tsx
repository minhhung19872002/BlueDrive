import { useState } from 'react'
import { Breadcrumb, Button, Card, Empty, Popconfirm, Progress, Segmented, Select, Space, Typography } from 'antd'
import { ClearOutlined } from '@ant-design/icons'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { listStorageUsage, pruneOldVersions, storageByFolder, type StorageFolderItem, type StorageItem } from '@/api/sharing'
import PageHeader from '@/components/PageHeader'
import { useDriveActions } from '@/features/drive/actions/useDriveActions'
import DriveItemTable from '@/features/drive/lists/DriveItemTable'
import { useMyWorkspaces } from '@/features/drive/hooks'
import { itemKey } from '@/features/drive/utils'
import { useApiMutation } from '@/hooks/useApiMutation'
import { useServerTable } from '@/hooks/useServerTable'
import { useAuthStore } from '@/stores/auth'
import { formatBytes } from '@/utils/format'

/**
 * Spec 1.3 / 8.2 "Bộ nhớ": the files of my drive — or of a Space I manage — by the space they take (every kept version counts), largest
 * first, with what old versions take and "Xóa phiên bản cũ"; or, as SharePoint's "Storage metrics" (SP-054), folder by folder.
 */
export default function StoragePage() {
  const { t } = useTranslation()
  const user = useAuthStore((s) => s.user)
  const table = useServerTable<object>({})
  const [workspaceId, setWorkspaceId] = useState<string | null>(() => new URLSearchParams(window.location.search).get('workspaceId'))
  const [view, setView] = useState<'files' | 'folders'>(() => (new URLSearchParams(window.location.search).get('view') === 'folders' ? 'folders' : 'files'))
  const workspaces = useMyWorkspaces()
  const managed = (workspaces.data ?? []).filter((w) => w.type !== 'personal' && (w.myRole === 'owner' || w.myRole === 'manager'))
  const space = managed.find((w) => w.id === workspaceId)
  const list = useQuery({
    queryKey: ['storage-usage', table.params, workspaceId],
    queryFn: () => listStorageUsage(table.params, workspaceId),
    placeholderData: keepPreviousData,
    enabled: view === 'files',
  })
  const prune = useApiMutation(pruneOldVersions, {
    invalidate: [['storage-usage'], ['me']],
    successMessage: (r) => t('storagePage.pruned', { count: r.deleted, size: formatBytes(r.freedBytes) }),
  })
  const describe = view === 'folders' ? 'storagePage.descriptionFolders' : 'storagePage.description'
  const items = list.data?.items ?? []
  const actions = useDriveActions({ siblingFileIds: items.map((i) => i.item.id) })
  return (
    <>
      <PageHeader
        title={t('menu.storage')}
        description={
          space
            ? t(describe, { used: formatBytes(space.usedBytes), quota: space.quotaBytes > 0 ? formatBytes(space.quotaBytes) : t('storagePage.unlimited') })
            : user && !workspaceId
              ? t(describe, { used: formatBytes(user.usedBytes), quota: user.quotaBytes > 0 ? formatBytes(user.quotaBytes) : t('storagePage.unlimited') })
              : undefined
        }
        extra={
          <Space wrap>
            <Segmented<'files' | 'folders'>
              value={view}
              onChange={setView}
              options={[
                { value: 'files', label: t('storagePage.byFile') },
                { value: 'folders', label: t('storagePage.byFolder') },
              ]}
            />
            {managed.length > 0 && (
              <Select
                value={workspaceId ?? ''}
                onChange={(v: string) => setWorkspaceId(v || null)}
                style={{ minWidth: 220 }}
                options={[
                  { value: '', label: t('menu.myDrive') },
                  ...managed.map((w) => ({ value: w.id, label: w.name })),
                  ...(workspaceId && !space ? [{ value: workspaceId, label: t('storagePage.thisSite') }] : []),
                ]}
                aria-label={t('storagePage.place')}
              />
            )}
          </Space>
        }
      />
      {view === 'folders' ? (
        <FolderStorage key={workspaceId ?? ''} workspaceId={workspaceId} quotaBytes={space ? space.quotaBytes : workspaceId ? 0 : (user?.quotaBytes ?? 0)} />
      ) : (
      <Card styles={{ body: { padding: 0 } }}>
        <DriveItemTable<StorageItem>
          rows={items.map((r) => ({ key: itemKey(r.item), item: r.item, extra: r }))}
          loading={list.isFetching}
          actions={actions}
          extraColumns={[
            {
              title: t('storagePage.total'),
              key: 'total',
              width: 200,
              render: (_, row) =>
                row.extra && (
                  <span>
                    <strong>{formatBytes(row.extra.totalBytes)}</strong>
                    {row.extra.versions > 1 && (
                      <Typography.Text type="secondary"> · {t('storagePage.versions', { count: row.extra.versions })}</Typography.Text>
                    )}
                  </span>
                ),
            },
            {
              title: t('storagePage.oldVersions'),
              key: 'old',
              width: 220,
              render: (_, row) =>
                row.extra && row.extra.oldVersionBytes > 0 ? (
                  <Space size={4}>
                    <span>{formatBytes(row.extra.oldVersionBytes)}</span>
                      <Popconfirm
                        title={t('storagePage.pruneConfirm', { name: row.item.name, size: formatBytes(row.extra.oldVersionBytes) })}
                        okButtonProps={{ danger: true }}
                        onConfirm={() => prune.mutate(row.item.id)}
                      >
                        <Button size="small" type="link" danger icon={<ClearOutlined />} loading={prune.isPending && prune.variables === row.item.id}>
                          {t('storagePage.prune')}
                        </Button>
                      </Popconfirm>
                  </Space>
                ) : (
                  '—'
                ),
            },
          ]}
          pagination={table.pagination(list.data?.total)}
          onChange={table.onTableChange}
          empty={<Empty description={t('storagePage.empty')} style={{ padding: '32px 0' }} />}
        />
      </Card>
      )}
      {actions.dialogs}
    </>
  )
}

/** SP-054: the folders and files directly in a folder, each with what it takes (a folder with everything below it); opening a folder goes down. */
function FolderStorage({ workspaceId, quotaBytes }: { workspaceId: string | null; quotaBytes: number }) {
  const { t } = useTranslation()
  const table = useServerTable<object>({})
  const [folderId, setFolderId] = useState<string | null>(null)
  const view = useQuery({
    queryKey: ['storage-folders', table.params, workspaceId, folderId],
    queryFn: () => storageByFolder(table.params, workspaceId, folderId),
    placeholderData: keepPreviousData,
  })
  const items = view.data?.items.items ?? []
  const actions = useDriveActions({ siblingFileIds: items.filter((i) => i.item.type !== 'folder').map((i) => i.item.id), onOpenFolder: (f) => setFolderId(f.id) })
  const whole = view.data?.bytes ?? 0
  const path = view.data?.path ?? []
  return (
    <Card styles={{ body: { padding: 0 } }}>
      <Space wrap style={{ justifyContent: 'space-between', width: '100%', padding: '12px 16px' }}>
        <Breadcrumb
          items={path.map((c, i) => ({
            key: c.id ?? 'root',
            title:
              i < path.length - 1 ? (
                <Typography.Link ellipsis style={{ maxWidth: 200 }} title={c.name} onClick={() => setFolderId(c.id)}>
                  {c.name}
                </Typography.Link>
              ) : (
                <Typography.Text strong ellipsis style={{ maxWidth: 240 }} title={c.name}>
                  {c.name}
                </Typography.Text>
              ),
          }))}
        />
        <Typography.Text type="secondary">
          {quotaBytes > 0 && !folderId
            ? t('storagePage.folderOfQuota', { used: formatBytes(whole), quota: formatBytes(quotaBytes) })
            : t('storagePage.folderTotal', { used: formatBytes(whole) })}
        </Typography.Text>
      </Space>
      <DriveItemTable<StorageFolderItem>
        rows={items.map((r) => ({ key: itemKey(r.item), item: r.item, extra: r }))}
        loading={view.isFetching}
        actions={actions}
        extraColumns={[
          {
            title: t('storagePage.total'),
            key: 'total',
            width: 220,
            render: (_, row) =>
              row.extra && (
                <Space orientation="vertical" size={0} style={{ width: '100%' }}>
                  <span>
                    <strong>{formatBytes(row.extra.totalBytes)}</strong>
                    {row.item.type === 'folder' && <Typography.Text type="secondary"> · {t('storagePage.files', { count: row.extra.files })}</Typography.Text>}
                  </span>
                  <Progress
                    percent={whole > 0 ? Math.round((row.extra.totalBytes / whole) * 1000) / 10 : 0}
                    size="small"
                    status="normal"
                    format={(p) => `${p}%`}
                    aria-label={t('storagePage.share')}
                  />
                </Space>
              ),
          },
        ]}
        pagination={table.pagination(view.data?.items.total)}
        onChange={table.onTableChange}
        empty={<Empty description={t('storagePage.folderEmpty')} style={{ padding: '32px 0' }} />}
      />
      {actions.dialogs}
    </Card>
  )
}

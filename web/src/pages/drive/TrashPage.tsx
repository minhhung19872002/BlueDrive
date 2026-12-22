import { useMemo, useState } from 'react'
import { App, Button, Card, Empty, Input, Result, Segmented, Select, Space, Table, Tag, Tooltip, Typography } from 'antd'
import { ClearOutlined, DeleteOutlined, HistoryOutlined, UndoOutlined } from '@ant-design/icons'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { emptyTrash, listMyTrash, listTrash, purgeItems, restoreItems } from '@/api/drive'
import { qk } from '@/api/queryKeys'
import PageHeader from '@/components/PageHeader'
import FileTypeIcon from '@/features/drive/components/FileTypeIcon'
import { useMyWorkspaces } from '@/features/drive/hooks'
import { itemKey, parseKey } from '@/features/drive/utils'
import { useApiMutation } from '@/hooks/useApiMutation'
import { useCan } from '@/hooks/usePermissions'
import { useServerTable } from '@/hooks/useServerTable'
import { useAuthStore } from '@/stores/auth'
import type { TrashItem } from '@/types/drive'
import { extensionOf, formatBytes, formatDateTime } from '@/utils/format'

const MANAGING_ROLES = ['owner', 'manager', 'editor']
/** Spec 8.1: who sees the second stage of a Space's trash (and the owner of a Drive). */
const SECOND_STAGE_ROLES = ['owner', 'manager']
/** "Thùng rác của tôi" (default, like Google Drive): mine, everywhere — not one workspace. */
const MINE = 'mine'

/** Thùng rác (#61–62): per workspace, who deleted / when / original location; restore, purge, empty. */
export default function TrashPage() {
  const { t } = useTranslation()
  const { modal } = App.useApp()
  const can = useCan()
  const personalId = useAuthStore((s) => s.user?.personalWorkspaceId ?? null)
  const workspaces = useMyWorkspaces()
  // ?workspace=<id> opens a Space's trash directly (BlueSite "Nội dung site" → Thùng rác).
  const [search] = useSearchParams()
  const navigate = useNavigate()
  const [view, setView] = useState<string>(search.get('workspace') ?? MINE)
  const mine = view === MINE
  const workspaceId = mine ? null : view
  const [selected, setSelected] = useState<string[]>([])
  const [stage, setStage] = useState<1 | 2>(1)
  const table = useServerTable<{ q?: string }>({})

  const options = useMemo(
    () =>
      (workspaces.data ?? [])
        .filter((w) => w.type === 'personal' || (w.myRole && MANAGING_ROLES.includes(w.myRole)))
        .map((w) => ({ value: w.id, label: w.type === 'personal' ? t('trash.myDriveFull') : t('trash.groupFull', { name: w.name }) })),
    [workspaces.data, t],
  )

  const current = workspaces.data?.find((w) => w.id === workspaceId)
  // "Tài liệu của tôi": its owner uses its trash whatever the system role (like Google Drive); a group's trash needs the role's functions.
  const may = (perm: string) => mine || (!!workspaceId && workspaceId === personalId) || can(perm)
  // The second stage (spec 8.1) is for who manages a group and for administrators; a user has one trash for their own drive.
  const secondStage =
    can('workspace.admin') || (current?.type !== 'personal' && !!current?.myRole && SECOND_STAGE_ROLES.includes(current.myRole))
  const shownStage = secondStage ? stage : 1
  // The second stage of "Thùng rác của tôi" is my drive's.
  const stageTwoOfMine = mine && shownStage === 2

  const trash = useQuery({
    queryKey: [...qk.trash(workspaceId ?? MINE), table.params, shownStage],
    queryFn: () =>
      mine && !stageTwoOfMine ? listMyTrash(table.params) : listTrash(stageTwoOfMine ? personalId! : workspaceId!, table.params, shownStage),
    enabled: mine ? !stageTwoOfMine || !!personalId : !!workspaceId && may('trash.view'),
    placeholderData: keepPreviousData,
  })

  const after = { invalidate: [qk.drive, qk.workspaces, qk.me], onSuccess: () => setSelected([]) }
  const restore = useApiMutation(() => restoreItems(selected.map(parseKey)), {
    ...after,
    successMessage: (r) => t('trash.restored', { count: r.restored }),
  })
  const purge = useApiMutation(() => purgeItems(selected.map(parseKey)), {
    ...after,
    successMessage: (r) => t('trash.purged', { count: r.purged }),
  })
  const empty = useApiMutation(() => emptyTrash(workspaceId!, shownStage), {
    ...after,
    successMessage: (r) => t('trash.emptied', { count: r.purged }),
  })

  if (!may('trash.view')) {
    return <Result status="403" title={t('auth.forbiddenTitle')} subTitle={t('trash.noPermission')} />
  }

  const confirmPurge = () =>
    modal.confirm({
      title: t('trash.purgeTitle'),
      content: t(shownStage === 2 ? 'trash.purgeConfirm2' : 'trash.purgeConfirm', { count: selected.length }),
      okText: t('trash.purge'),
      okButtonProps: { danger: true },
      cancelText: t('common.cancel'),
      onOk: () => purge.mutateAsync().catch(() => undefined),
    })
  const confirmEmpty = () =>
    modal.confirm({
      title: t('trash.emptyTitle'),
      content: t(shownStage === 2 ? 'trash.emptyConfirm2' : 'trash.emptyConfirm'),
      okText: t('trash.empty'),
      okButtonProps: { danger: true },
      cancelText: t('common.cancel'),
      onOk: () => empty.mutateAsync().catch(() => undefined),
    })

  const total = trash.data?.total ?? 0

  return (
    <>
      <PageHeader
        title={t('menu.trash')}
        description={mine ? t('trash.mineHint') : t('trash.hint')}
        extra={
          <Space wrap>
            {(mine ? !!personalId : workspaceId === personalId || (!!current?.myRole && SECOND_STAGE_ROLES.includes(current.myRole))) && (
              <Button icon={<HistoryOutlined />} onClick={() => navigate(mine ? '/restore' : `/restore?workspace=${workspaceId}`)}>
                {t('restore.open')}
              </Button>
            )}
            {!mine && may('trash.delete') && (
              <Button danger icon={<ClearOutlined />} onClick={confirmEmpty} disabled={!workspaceId || total === 0} loading={empty.isPending}>
                {t('trash.empty')}
              </Button>
            )}
          </Space>
        }
      />
      <Card styles={{ body: { padding: 0 } }}>
        <Space wrap style={{ padding: 16 }}>
          <Select
            value={view}
            onChange={(v: string) => {
              setView(v)
              setSelected([])
              setStage(1)
              table.resetFilter()
            }}
            options={[{ value: MINE, label: t('trash.mine') }, ...options]}
            loading={workspaces.isLoading}
            style={{ minWidth: 260 }}
            aria-label={t('trash.workspace')}
          />
          {secondStage && (
            <Segmented
              value={shownStage}
              onChange={(v) => {
                setStage(v as 1 | 2)
                setSelected([])
              }}
              options={[
                { value: 1, label: t('trash.stage1') },
                { value: 2, label: t('trash.stage2') },
              ]}
              aria-label={t('trash.stageLabel')}
            />
          )}
          <Input.Search
            allowClear
            placeholder={t('trash.search')}
            onSearch={(q) => table.setFilter({ q: q.trim() || undefined })}
            style={{ width: 240 }}
          />
          {selected.length > 0 && (
            <>
              <Typography.Text>{t('trash.selected', { count: selected.length })}</Typography.Text>
              {may('trash.edit') && (
                <Button type="primary" icon={<UndoOutlined />} onClick={() => restore.mutate()} loading={restore.isPending}>
                  {t('trash.restore')}
                </Button>
              )}
              {may('trash.delete') && (
                <Button danger icon={<DeleteOutlined />} onClick={confirmPurge} loading={purge.isPending}>
                  {t('trash.purge')}
                </Button>
              )}
            </>
          )}
        </Space>
        <Table<TrashItem>
          rowKey={itemKey}
          dataSource={trash.data?.items ?? []}
          loading={trash.isFetching}
          pagination={table.pagination(trash.data?.total)}
          onChange={table.onTableChange}
          rowSelection={{ selectedRowKeys: selected, onChange: (keys) => setSelected(keys as string[]) }}
          scroll={{ x: 900 }}
          locale={{ emptyText: <Empty description={t('empty.trash')} style={{ padding: '32px 0' }} /> }}
          columns={[
            {
              title: t('drive.colName'),
              key: 'name',
              ellipsis: true,
              render: (_, r) => (
                <Space>
                  <FileTypeIcon type={r.type} mediaType={r.mediaType} extension={extensionOf(r.name)} size={20} />
                  <span title={r.name}>{r.name}</span>
                </Space>
              ),
            },
            {
              title: t('trash.originalLocation'),
              key: 'location',
              width: 240,
              render: (_, r) => (
                <Space orientation="vertical" size={0}>
                  <Typography.Text ellipsis style={{ maxWidth: 220 }} title={r.originalLocation}>
                    {r.originalLocation}
                  </Typography.Text>
                  {!r.originalLocationExists && (
                    <Tooltip title={t('trash.locationGoneHint')}>
                      <Tag color="orange">{t('trash.locationGone')}</Tag>
                    </Tooltip>
                  )}
                </Space>
              ),
            },
            { title: t('trash.deletedBy'), key: 'deletedBy', width: 160, ellipsis: true, render: (_, r) => r.deletedByName ?? '—' },
            { title: t('trash.deletedAt'), key: 'deletedAt', width: 150, render: (_, r) => formatDateTime(r.deletedAt) },
            {
              title: t('trash.purgeAt'),
              key: 'purgeAt',
              width: 150,
              render: (_, r) => <Typography.Text type="danger">{formatDateTime(r.purgeAt)}</Typography.Text>,
            },
            { title: t('drive.colSize'), key: 'size', width: 100, align: 'right', render: (_, r) => formatBytes(r.sizeBytes) },
          ]}
        />
      </Card>
    </>
  )
}

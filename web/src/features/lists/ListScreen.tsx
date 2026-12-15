import { useEffect, useMemo, useState } from 'react'
import { Alert, App, Button, Dropdown, Empty, Input, Modal, Popconfirm, Result, Select, Space, Spin, Tag, Typography, Upload } from 'antd'
import {
  BellOutlined, DeleteOutlined, DownloadOutlined, EditOutlined, FilterOutlined, PlusOutlined, SettingOutlined, TableOutlined, UploadOutlined,
} from '@ant-design/icons'
import ListFavoriteButton from './ListFavoriteButton'
import { useInfiniteQuery, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router-dom'
import {
  bulkUpdate, deleteItems, exportList, getForm, getList, importItems, listColumns, listKeys, listRules, listViews, previewImport, queryItems, saveRule, visitList,
  type ItemsPage, type ListColumn, type ListFilter, type ListView,
} from '@/api/lists'
import type { Site } from '@/api/sites'
import { saveBlob } from '@/api/http'
import { useApiMutation } from '@/hooks/useApiMutation'
import { useDebouncedValue } from '@/hooks/useDebouncedValue'
import ItemPanel from './ItemPanel'
import ListGrid from './ListGrid'
import { BoardView, CalendarView, GalleryView } from './ListBoards'
import { ViewEditor } from './SchemaEditors'
import MetadataTree from './MetadataTree'
import type { FieldEnv } from './FieldInput'

/** Filter pane (spec 6.4.3): values of choice, yes/no and person columns, ANDed between columns ("in" within one). */
function FilterPane({ columns, value, onChange }: { columns: ListColumn[]; value: Record<string, unknown[]>; onChange: (v: Record<string, unknown[]>) => void }) {
  const { t } = useTranslation()
  const filterable = columns.filter((c) => ['choice', 'multi_choice', 'boolean'].includes(c.type))
  if (filterable.length === 0) return <Typography.Text type="secondary">{t('lists.filters.none')}</Typography.Text>
  return (
    <Space wrap>
      {filterable.map((c) => (
        <Select
          key={c.key}
          mode="multiple"
          allowClear
          style={{ minWidth: 180 }}
          placeholder={c.name}
          aria-label={c.name}
          value={(value[c.key] ?? []) as string[]}
          onChange={(v) => onChange({ ...value, [c.key]: v })}
          options={c.type === 'boolean' ? [{ value: true as unknown as string, label: t('lists.yes') }, { value: false as unknown as string, label: t('lists.no') }] : c.choices.map((x) => ({ value: x, label: x }))}
        />
      ))}
    </Space>
  )
}

function ImportDialog({ listId, columns, onClose }: { listId: string; columns: ListColumn[]; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [file, setFile] = useState<File | null>(null)
  const [headers, setHeaders] = useState<string[]>([])
  const [mapping, setMapping] = useState<Record<string, string>>({})
  const run = useApiMutation(() => importItems(listId, file!, mapping), {
    onSuccess: (r) => {
      void qc.invalidateQueries({ queryKey: ['lists', listId] })
      Modal.info({
        title: t('lists.import.done', { count: r.imported }),
        content: r.errors.length > 0 && <ul>{r.errors.slice(0, 20).map((e) => <li key={e.row}>{t('lists.import.row', { row: e.row })}: {e.message}</li>)}</ul>,
      })
      onClose()
    },
  })
  const writable = columns.filter((c) => c.type !== 'calculated')
  return (
    <Modal open title={t('lists.import.title')} onCancel={onClose} onOk={() => run.mutate()} okButtonProps={{ disabled: !file || Object.keys(mapping).length === 0 }} confirmLoading={run.isPending} okText={t('lists.import.run')}>
      <Space orientation="vertical" style={{ width: '100%' }}>
        <Upload accept=".xlsx,.csv" maxCount={1} beforeUpload={async (f) => {
          setFile(f)
          const p = await previewImport(f, listId)
          setHeaders(p.columns.map((c) => c.header))
          setMapping(Object.fromEntries(p.columns.flatMap((c) => {
            const match = writable.find((x) => x.name.toLowerCase() === c.header.toLowerCase() || x.key === c.header.toLowerCase())
            return match ? [[c.header, match.key]] : []
          })))
          return false
        }}>
          <Button icon={<UploadOutlined />}>{t('lists.import.choose')}</Button>
        </Upload>
        {headers.map((h) => (
          <Space key={h}>
            <Typography.Text style={{ width: 180, display: 'inline-block' }}>{h}</Typography.Text>
            <Select allowClear style={{ width: 220 }} value={mapping[h]} aria-label={h} placeholder={t('lists.import.skip')}
              onChange={(v) => setMapping((m) => { const n = { ...m }; if (v) n[h] = v; else delete n[h]; return n })}
              options={writable.map((c) => ({ value: c.key, label: c.name }))} />
          </Space>
        ))}
      </Space>
    </Modal>
  )
}

/** A list (spec 6.4): its views, commands, items. */
export default function ListScreen({ site, listId }: { site: Site; listId: string }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [params, setParams] = useSearchParams()
  const list = useQuery({ queryKey: listKeys.list(listId), queryFn: () => getList(listId), retry: 0 })
  // "Danh sách của tôi" (SP-230) remembers the lists opened; a failed record is of no concern to the person.
  useEffect(() => {
    visitList(listId).catch(() => undefined)
  }, [listId])
  const columns = useQuery({ queryKey: listKeys.columns(listId), queryFn: () => listColumns(listId), enabled: list.isSuccess })
  const views = useQuery({ queryKey: listKeys.views(listId), queryFn: () => listViews(listId), enabled: list.isSuccess })
  const form = useQuery({ queryKey: listKeys.form(listId), queryFn: () => getForm(listId), enabled: list.isSuccess })
  const rules = useQuery({ queryKey: listKeys.rules(listId), queryFn: () => listRules(listId), enabled: list.isSuccess })
  const [search, setSearch] = useState('')
  const term = useDebouncedValue(search)
  const [pane, setPane] = useState<Record<string, unknown[]>>({})
  const [showFilters, setShowFilters] = useState(false)
  const [gridMode, setGridMode] = useState(false)
  const [selected, setSelected] = useState<string[]>([])
  const [editView, setEditView] = useState<ListView | 'new' | null>(null)
  const [importing, setImporting] = useState(false)
  const view: ListView | undefined = useMemo(() => {
    const all = views.data ?? []
    return all.find((v) => v.id === params.get('view')) ?? all.find((v) => v.isDefault) ?? all[0]
  }, [views.data, params])
  const openItem = params.get('item')
  const [metadata, setMetadata] = useState<{ column: string; terms: string[] } | null>(null)
  const filters: ListFilter[] = [
    ...Object.entries(pane).filter(([, v]) => v.length > 0).map(([column, v]) => ({ column, op: 'in' as const, value: v })),
    ...(metadata ? [{ column: metadata.column, op: 'in' as const, value: metadata.terms }] : []),
  ]
  const flat = view && (view.kind === 'list' || view.kind === 'compact' || view.kind === 'gallery')
  const items = useInfiniteQuery({
    queryKey: ['lists', listId, 'items', view?.id, filters, term],
    enabled: !!view && !!flat,
    initialPageParam: { cursor: null as string | null, page: 1 },
    queryFn: ({ pageParam }) => queryItems(listId, { viewId: view!.id, filters, search: term || null, cursor: pageParam.cursor, page: pageParam.page, pageSize: 100 }),
    getNextPageParam: (last: ItemsPage, all) =>
      last.nextCursor ? { cursor: last.nextCursor, page: all.length + 1 } : (last.pagedByNumber || last.groups) && last.items.length === last.pageSize ? { cursor: null, page: all.length + 1 } : undefined,
  })
  const pages = items.data?.pages ?? []
  const merged: ItemsPage | undefined = pages.length
    ? { ...pages[0], items: pages.flatMap((p) => p.items), people: Object.assign({}, ...pages.map((p) => p.people)), lookups: Object.assign({}, ...pages.map((p) => p.lookups)), terms: Object.assign({}, ...pages.map((p) => p.terms ?? {})) }
    : undefined
  const remove = useApiMutation(() => deleteItems(listId, selected), {
    successMessage: t('lists.deleted'),
    onSuccess: () => {
      setSelected([])
      void qc.invalidateQueries({ queryKey: ['lists', listId] })
    },
  })
  const saveGrid = useApiMutation((changes: { id: string; values: Record<string, unknown> }[]) => bulkUpdate(listId, changes), {
    successMessage: t('lists.grid.saved'),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['lists', listId] }),
  })
  const myAlert = (rules.data ?? []).find((r) => r.personal)
  const alertMe = useApiMutation((trigger: 'item_created' | 'column_changed') => saveRule(listId, { trigger, condition: {}, action: 'notify', recipients: { email: true }, enabled: true, personal: true }), {
    successMessage: t('lists.alert.on'),
    onSuccess: () => void qc.invalidateQueries({ queryKey: listKeys.rules(listId) }),
  })

  if (list.isError) return <Result status="404" title={t('lists.notFound')} />
  if (!list.data || !columns.data) return <Spin />
  const l = list.data
  const env: FieldEnv = { listId, spaceId: site.spaceId, assetsLibraryId: site.assetsLibraryId, people: merged?.people ?? {}, lookups: merged?.lookups ?? {} }
  const setView = (id: string) => setParams((p) => { p.set('view', id); p.delete('item'); return p })
  const doExport = async (format: 'xlsx' | 'csv') => {
    const r = await exportList(listId, { viewId: view?.id, filters, search: term || null, format })
    saveBlob(r.blob, r.fileName)
  }
  const common = view ? { listId, view, columns: columns.data, filters, search: term, onOpen: (id: string) => setParams((p) => { p.set('item', id); return p }) } : null
  return (
    <Space orientation="vertical" size={12} style={{ width: '100%' }} className="bs-list">
      <Space wrap style={{ width: '100%', justifyContent: 'space-between' }}>
        <div>
          <Space size={4} align="center">
            <Typography.Title level={3} style={{ margin: 0 }}>{l.title}</Typography.Title>
            <ListFavoriteButton listId={listId} />
          </Space>
          {l.description && <Typography.Text type="secondary">{l.description}</Typography.Text>}
        </div>
        <Space wrap>
          <Select
            style={{ minWidth: 200 }}
            value={view?.id}
            onChange={setView}
            aria-label={t('lists.views.choose')}
            options={(views.data ?? []).map((v) => ({ value: v.id, label: <Space>{v.name}{v.personal && <Tag>{t('lists.views.personalTag')}</Tag>}</Space> }))}
            popupRender={(menu) => (
              <>
                {menu}
                <Button type="link" icon={<PlusOutlined />} onClick={() => setEditView('new')}>{t('lists.views.add')}</Button>
              </>
            )}
          />
          {view && (!view.personal ? l.rights.manage : true) && <Button icon={<EditOutlined />} aria-label={t('lists.views.edit')} onClick={() => setEditView(view)} />}
          {l.rights.manage && (
            <Link to={`/sites/${site.alias}/lists/${listId}/settings`}>
              <Button icon={<SettingOutlined />}>{t('lists.settings.title')}</Button>
            </Link>
          )}
        </Space>
      </Space>
      <Space wrap>
        {l.rights.addItems && <Button type="primary" icon={<PlusOutlined />} onClick={() => setParams((p) => { p.set('item', 'new'); return p })}>{t('lists.newItem')}</Button>}
        {l.rights.editItems && flat && view?.kind !== 'gallery' && (
          <Button icon={<TableOutlined />} type={gridMode ? 'primary' : 'default'} ghost={gridMode} onClick={() => setGridMode((g) => !g)}>
            {gridMode ? t('lists.grid.exit') : t('lists.grid.enter')}
          </Button>
        )}
        {selected.length > 0 && l.rights.deleteItems && (
          <Popconfirm title={t('lists.deleteConfirm', { count: selected.length })} onConfirm={() => remove.mutate()}>
            <Button danger icon={<DeleteOutlined />}>{t('lists.delete', { count: selected.length })}</Button>
          </Popconfirm>
        )}
        <Dropdown menu={{ items: [{ key: 'xlsx', label: 'Excel (.xlsx)', onClick: () => void doExport('xlsx') }, { key: 'csv', label: 'CSV', onClick: () => void doExport('csv') }] }}>
          <Button icon={<DownloadOutlined />}>{t('lists.export')}</Button>
        </Dropdown>
        {l.rights.addItems && <Button icon={<UploadOutlined />} onClick={() => setImporting(true)}>{t('lists.import.title')}</Button>}
        {myAlert ? (
          <Tag icon={<BellOutlined />} color="blue">{t('lists.alert.active')}</Tag>
        ) : (
          <Dropdown menu={{ items: [
            { key: 'c', label: t('lists.alert.created'), onClick: () => alertMe.mutate('item_created') },
            { key: 'm', label: t('lists.alert.changed'), onClick: () => alertMe.mutate('column_changed') },
          ] }}>
            <Button icon={<BellOutlined />}>{t('lists.alert.title')}</Button>
          </Dropdown>
        )}
        <Input.Search allowClear style={{ width: 240 }} placeholder={t('lists.search')} value={search} onChange={(e) => setSearch(e.target.value)} aria-label={t('lists.search')} />
        <Button icon={<FilterOutlined />} type={showFilters ? 'primary' : 'default'} ghost={showFilters} onClick={() => setShowFilters((s) => !s)}>{t('lists.filters.title')}</Button>
      </Space>
      {showFilters && <FilterPane columns={columns.data} value={pane} onChange={setPane} />}
      {merged?.totalIsLowerBound === false && merged.total >= 0 && flat && (
        <Typography.Text type="secondary">{t('lists.count', { count: merged.total })}</Typography.Text>
      )}
      {merged?.totalIsLowerBound && <Typography.Text type="secondary">{t('lists.countMore', { count: merged.total })}</Typography.Text>}
      {!view && <Empty />}
      {(() => {
        // Metadata navigation (spec 6.6): the first term or catalog column's tree filters the view.
        const termColumn = columns.data.find((c) => (c.type === 'term' && c.termSetId) || (c.type === 'catalog' && c.catalogId))
        const setId = termColumn ? (termColumn.type === 'term' ? termColumn.termSetId : termColumn.catalogId) : null
        return termColumn && setId && flat ? (
          <MetadataTree setId={setId} title={termColumn.name} onSelect={(terms) => setMetadata(terms ? { column: termColumn.key, terms } : null)} />
        ) : null
      })()}
      {view && common && view.kind === 'board' && <BoardView {...common} />}
      {view && common && view.kind === 'calendar' && <CalendarView {...common} />}
      {view && flat && (items.isLoading ? <Spin /> : merged && (
        view.kind === 'gallery'
          ? <GalleryView items={merged.items} page={merged} view={view} columns={columns.data} onOpen={common!.onOpen} />
          : <ListGrid view={view} columns={columns.data} page={merged} items={merged.items} compact={view.kind === 'compact'} gridMode={gridMode} selected={selected}
              onSelect={setSelected} onOpen={common!.onOpen} onSaveGrid={async (c) => { await saveGrid.mutateAsync(c) }} saving={saveGrid.isPending} env={env} />
      ))}
      {items.hasNextPage && (
        <Button onClick={() => void items.fetchNextPage()} loading={items.isFetchingNextPage}>{t('lists.loadMore')}</Button>
      )}
      {l.settings.contentApproval && !l.rights.viewDrafts && <Alert type="info" showIcon title={t('lists.approvalNote')} />}
      {openItem && (
        <ItemPanel list={l} columns={columns.data} layout={form.data?.layout ?? null} itemId={openItem} env={env} onClose={() => setParams((p) => { p.delete('item'); return p })} />
      )}
      {editView && (
        <ViewEditor list={l} columns={columns.data} view={editView === 'new' ? null : editView} onClose={() => setEditView(null)} onSaved={(id) => { setEditView(null); setView(id); message.success(t('lists.views.saved')) }} />
      )}
      {importing && <ImportDialog listId={listId} columns={columns.data} onClose={() => setImporting(false)} />}
    </Space>
  )
}

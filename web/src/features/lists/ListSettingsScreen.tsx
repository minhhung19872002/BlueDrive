import { useState } from 'react'
import { App, Button, Card, Checkbox, Col, Form, Input, Modal, Popconfirm, Radio, Row, Select, Space, Spin, Switch, Table, Tabs, Tag, Typography } from 'antd'
import { AddonInputNumber } from '@/components/WithAddon'
import { ArrowDownOutlined, ArrowUpOutlined, CopyOutlined, DeleteOutlined, EditOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import {
  deleteColumn, deleteList, deleteRule, deleteView, deletedItems, getForm, getList, listColumns, listKeys, listRules, listViews, reorderColumns, restoreItems,
  saveForm, saveRule, setFormLink, updateList,
  type FormLayout, type ListColumn, type ListRule, type ListSettings, type ListView, type RuleAction, type RuleTrigger, type SiteListInfo,
} from '@/api/lists'
import type { Site } from '@/api/sites'
import UserPicker from '@/pages/admin/userGroups/UserPicker'
import PeopleAccessTab from '@/features/sharing/PeopleAccessTab'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatDateTime } from '@/utils/format'
import { ColumnEditor, ViewEditor } from './SchemaEditors'
import { ContainerContentTypes } from './ContentTypesScreen'
import { AddFromSiteColumns } from './SiteColumns'

function General({ list }: { list: SiteListInfo }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [title, setTitle] = useState(list.title)
  const [description, setDescription] = useState(list.description ?? '')
  const [s, setS] = useState<ListSettings>(list.settings)
  const set = (patch: Partial<ListSettings>) => setS((x) => ({ ...x, ...patch }))
  const save = useApiMutation(() => updateList(list.id, { title, description: description || null, settings: s }), {
    successMessage: t('lists.settings.saved'),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['lists'] }),
  })
  return (
    <Form layout="vertical" style={{ maxWidth: 720 }}>
      <Form.Item label={t('lists.settings.name')} required><Input value={title} maxLength={255} onChange={(e) => setTitle(e.target.value)} /></Form.Item>
      <Form.Item label={t('lists.settings.description')}><Input.TextArea rows={2} maxLength={2000} value={description} onChange={(e) => setDescription(e.target.value)} /></Form.Item>
      <Space orientation="vertical">
        <Checkbox checked={s.showInNavigation} onChange={(e) => set({ showInNavigation: e.target.checked })}>{t('lists.settings.navigation')}</Checkbox>
        <Space>
          <Checkbox checked={s.versioning} onChange={(e) => set({ versioning: e.target.checked })}>{t('lists.settings.versioning')}</Checkbox>
          {s.versioning && <AddonInputNumber min={1} max={50000} value={s.versionLimit} onChange={(v) => set({ versionLimit: v ?? 500 })} addonAfter={t('lists.settings.versionsKept')} />}
        </Space>
        <Checkbox checked={s.attachments} onChange={(e) => set({ attachments: e.target.checked })}>{t('lists.settings.attachments')}</Checkbox>
        <Checkbox checked={s.comments} onChange={(e) => set({ comments: e.target.checked })}>{t('lists.settings.comments')}</Checkbox>
        <Checkbox checked={s.contentApproval} onChange={(e) => set({ contentApproval: e.target.checked })}>{t('lists.settings.approval')}</Checkbox>
      </Space>
      <Row gutter={16} style={{ marginTop: 16 }}>
        <Col xs={24} md={12}>
          <Form.Item label={t('lists.settings.itemRead')}>
            <Radio.Group value={s.itemRead} onChange={(e) => set({ itemRead: e.target.value })}>
              <Space orientation="vertical"><Radio value="all">{t('lists.settings.allItems')}</Radio><Radio value="own">{t('lists.settings.ownItems')}</Radio></Space>
            </Radio.Group>
          </Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item label={t('lists.settings.itemEdit')}>
            <Radio.Group value={s.itemEdit} onChange={(e) => set({ itemEdit: e.target.value })}>
              <Space orientation="vertical"><Radio value="all">{t('lists.settings.allItems')}</Radio><Radio value="own">{t('lists.settings.ownItems')}</Radio></Space>
            </Radio.Group>
          </Form.Item>
        </Col>
      </Row>
      <Form.Item label={t('lists.settings.validation')} extra={t('lists.settings.validationHint')}>
        <Input className="bs-mono" value={s.validation ?? ''} onChange={(e) => set({ validation: e.target.value || null })} placeholder="=[End]>=[Start]" />
      </Form.Item>
      <Form.Item label={t('lists.columns.validationMessage')}>
        <Input maxLength={500} value={s.validationMessage ?? ''} onChange={(e) => set({ validationMessage: e.target.value || null })} />
      </Form.Item>
      <Button type="primary" loading={save.isPending} disabled={!title.trim()} onClick={() => save.mutate()}>{t('common.save')}</Button>
    </Form>
  )
}

function Columns({ list }: { list: SiteListInfo }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const columns = useQuery({ queryKey: listKeys.columns(list.id), queryFn: () => listColumns(list.id) })
  const [editing, setEditing] = useState<ListColumn | 'new' | null>(null)
  const remove = useApiMutation((id: string) => deleteColumn(list.id, id), { successMessage: t('lists.columns.deleted'), onSuccess: () => void qc.invalidateQueries({ queryKey: ['lists', list.id] }) })
  const move = useApiMutation((order: string[]) => reorderColumns(list.id, order), { onSuccess: () => void qc.invalidateQueries({ queryKey: listKeys.columns(list.id) }) })
  const rows = columns.data ?? []
  const shift = (i: number, d: number) => {
    const ids = rows.filter((c) => !c.system).map((c) => c.id)
    const at = ids.indexOf(rows[i].id)
    const to = at + d
    if (at < 0 || to < 0 || to >= ids.length) return
    ;[ids[at], ids[to]] = [ids[to], ids[at]]
    move.mutate(ids)
  }
  return (
    <>
      <Space wrap style={{ marginBottom: 12 }}>
        <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing('new')}>{t('lists.columns.add')}</Button>
        <AddFromSiteColumns containerId={list.id} kind="list" onAdded={() => void qc.invalidateQueries({ queryKey: ['lists', list.id] })} />
      </Space>
      <Table<ListColumn>
        rowKey="id"
        size="small"
        loading={columns.isLoading}
        dataSource={rows}
        pagination={false}
        scroll={{ x: 640 }}
        columns={[
          { title: t('lists.columns.name'), dataIndex: 'name', render: (v: string, c) => <Space>{v}{c.hidden && <Tag>{t('lists.columns.hiddenTag')}</Tag>}</Space> },
          { title: t('lists.columns.type'), dataIndex: 'type', render: (v: string) => t(`lists.types.${v}`) },
          { title: t('lists.columns.required'), dataIndex: 'required', render: (v: boolean) => (v ? '✓' : '') },
          { title: t('lists.columns.indexed'), dataIndex: 'isIndexed', render: (v: boolean) => (v ? '✓' : '') },
          {
            key: 'a',
            render: (_, c, i) => (
              <Space>
                {!c.system && <Button size="small" icon={<ArrowUpOutlined />} aria-label={t('lists.columns.moveUp')} onClick={() => shift(i, -1)} />}
                {!c.system && <Button size="small" icon={<ArrowDownOutlined />} aria-label={t('lists.columns.moveDown')} onClick={() => shift(i, 1)} />}
                <Button size="small" icon={<EditOutlined />} aria-label={t('common.edit')} onClick={() => setEditing(c)} />
                {!c.system && (
                  <Popconfirm title={t('lists.columns.deleteConfirm')} onConfirm={() => remove.mutate(c.id)}>
                    <Button size="small" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} />
                  </Popconfirm>
                )}
              </Space>
            ),
          },
        ]}
      />
      {editing && <ColumnEditor list={list} column={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  )
}

function Views({ list }: { list: SiteListInfo }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const views = useQuery({ queryKey: listKeys.views(list.id), queryFn: () => listViews(list.id) })
  const columns = useQuery({ queryKey: listKeys.columns(list.id), queryFn: () => listColumns(list.id) })
  const [editing, setEditing] = useState<ListView | 'new' | null>(null)
  const remove = useApiMutation((id: string) => deleteView(list.id, id), { onSuccess: () => void qc.invalidateQueries({ queryKey: listKeys.views(list.id) }) })
  return (
    <>
      <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing('new')} style={{ marginBottom: 12 }}>{t('lists.views.add')}</Button>
      <Table<ListView>
        rowKey="id"
        size="small"
        dataSource={views.data ?? []}
        pagination={false}
        columns={[
          { title: t('lists.views.name'), dataIndex: 'name', render: (v: string, r) => <Space>{v}{r.isDefault && <Tag color="blue">{t('lists.views.defaultTag')}</Tag>}{r.personal && <Tag>{t('lists.views.personalTag')}</Tag>}</Space> },
          { title: t('lists.views.kind'), dataIndex: 'kind', render: (v: string) => t(`lists.kinds.${v}`) },
          {
            key: 'a',
            render: (_, v) => (
              <Space>
                <Button size="small" icon={<EditOutlined />} aria-label={t('common.edit')} onClick={() => setEditing(v)} />
                <Popconfirm title={t('lists.views.deleteConfirm')} onConfirm={() => remove.mutate(v.id)}><Button size="small" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} /></Popconfirm>
              </Space>
            ),
          },
        ]}
      />
      {editing && columns.data && <ViewEditor list={list} columns={columns.data} view={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onSaved={() => setEditing(null)} />}
    </>
  )
}

function FormDesigner({ list }: { list: SiteListInfo }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const form = useQuery({ queryKey: listKeys.form(list.id), queryFn: () => getForm(list.id) })
  if (!form.data) return <Spin />
  return <FormDesignerInner key={JSON.stringify(form.data.layout)} list={list} columns={form.data.columns} initial={form.data.layout ?? {}} onSaved={() => void qc.invalidateQueries({ queryKey: listKeys.form(list.id) })} t={t} />
}

function FormDesignerInner({ list, columns, initial, onSaved, t }: { list: SiteListInfo; columns: ListColumn[]; initial: FormLayout; onSaved: () => void; t: (k: string) => string }) {
  const [layout, setLayout] = useState<FormLayout>(() => ({ sections: initial.sections?.length ? initial.sections : [{ title: '', columns: columns.map((c) => c.key) }], conditions: initial.conditions ?? {}, header: initial.header, footer: initial.footer }))
  const sections = layout.sections ?? []
  const used = new Set(sections.flatMap((s) => s.columns))
  const save = useApiMutation(() => saveForm(list.id, layout), { successMessage: t('lists.form.saved'), onSuccess: onSaved })
  const setSection = (i: number, patch: Partial<{ title: string; columns: string[] }>) => setLayout((l) => ({ ...l, sections: (l.sections ?? []).map((s, j) => (j === i ? { ...s, ...patch } : s)) }))
  return (
    <Space orientation="vertical" style={{ width: '100%', maxWidth: 820 }}>
      <Form layout="vertical">
        <Form.Item label={t('lists.form.header')}><Input.TextArea rows={2} maxLength={2000} value={layout.header ?? ''} onChange={(e) => setLayout({ ...layout, header: e.target.value })} /></Form.Item>
      </Form>
      {sections.map((s, i) => (
        <Card key={i} size="small" title={<Input value={s.title} placeholder={t('lists.form.sectionTitle')} onChange={(e) => setSection(i, { title: e.target.value })} aria-label={t('lists.form.sectionTitle')} />}
          extra={sections.length > 1 && <Button type="text" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} onClick={() => setLayout({ ...layout, sections: sections.filter((_, j) => j !== i) })} />}>
          <Select mode="multiple" style={{ width: '100%' }} value={s.columns} onChange={(v) => setSection(i, { columns: v })} aria-label={t('lists.form.columns')}
            options={columns.filter((c) => !used.has(c.key) || s.columns.includes(c.key)).map((c) => ({ value: c.key, label: c.name }))} />
        </Card>
      ))}
      <Button icon={<PlusOutlined />} onClick={() => setLayout({ ...layout, sections: [...sections, { title: '', columns: [] }] })}>{t('lists.form.addSection')}</Button>
      <Typography.Title level={5}>{t('lists.form.conditions')}</Typography.Title>
      <Typography.Text type="secondary">{t('lists.form.conditionsHint')}</Typography.Text>
      {columns.filter((c) => !c.required).map((c) => (
        <Space key={c.key} style={{ width: '100%' }}>
          <Typography.Text style={{ width: 200, display: 'inline-block' }}>{c.name}</Typography.Text>
          <Input className="bs-mono" style={{ width: 420 }} value={layout.conditions?.[c.key] ?? ''} placeholder='=[Status]="Blocked"' aria-label={`${t('lists.form.condition')} ${c.name}`}
            onChange={(e) => setLayout({ ...layout, conditions: { ...(layout.conditions ?? {}), [c.key]: e.target.value } })} />
        </Space>
      ))}
      <Form layout="vertical">
        <Form.Item label={t('lists.form.footer')}><Input.TextArea rows={2} maxLength={2000} value={layout.footer ?? ''} onChange={(e) => setLayout({ ...layout, footer: e.target.value })} /></Form.Item>
      </Form>
      <Button type="primary" loading={save.isPending} onClick={() => save.mutate()}>{t('common.save')}</Button>
    </Space>
  )
}

function RuleEditor({ list, columns, rule, onClose }: { list: SiteListInfo; columns: ListColumn[]; rule: ListRule | null; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [r, setR] = useState<Omit<ListRule, 'id'>>(() => rule ?? { name: '', trigger: 'column_changed', condition: {}, action: 'notify', recipients: { userIds: [], email: false }, enabled: true, personal: false })
  const save = useApiMutation(() => saveRule(list.id, r, rule?.id), { successMessage: t('lists.rules.saved'), onSuccess: () => { void qc.invalidateQueries({ queryKey: listKeys.rules(list.id) }); onClose() } })
  const writable = columns.filter((c) => c.type !== 'calculated').map((c) => ({ value: c.key, label: c.name }))
  return (
    <Modal open width={640} title={rule ? t('lists.rules.edit') : t('lists.rules.add')} onCancel={onClose} onOk={() => save.mutate()} confirmLoading={save.isPending} okText={t('common.save')}>
      <Form layout="vertical">
        <Form.Item label={t('lists.rules.name')}><Input value={r.name ?? ''} onChange={(e) => setR({ ...r, name: e.target.value })} /></Form.Item>
        <Form.Item label={t('lists.rules.when')}>
          <Select value={r.trigger} onChange={(trigger: RuleTrigger) => setR({ ...r, trigger, action: trigger === 'item_deleted' || trigger === 'date_reached' ? 'notify' : r.action })}
            options={(['item_created', 'column_changed', 'item_deleted', 'date_reached'] as RuleTrigger[]).map((x) => ({ value: x, label: t(`lists.rules.triggers.${x}`) }))} />
        </Form.Item>
        {(r.trigger === 'column_changed' || r.trigger === 'date_reached') && (
          <Space wrap>
            <Select style={{ width: 200 }} value={r.condition.column} onChange={(column) => setR({ ...r, condition: { ...r.condition, column } })} aria-label={t('lists.rules.column')}
              options={(r.trigger === 'date_reached' ? columns.filter((c) => c.type === 'date_time') : columns).map((c) => ({ value: c.key, label: c.name }))} placeholder={t('lists.rules.column')} />
            {r.trigger === 'column_changed' && (
              <Input style={{ width: 200 }} placeholder={t('lists.rules.equals')} value={r.condition.equals == null ? '' : String(r.condition.equals)} onChange={(e) => setR({ ...r, condition: { ...r.condition, equals: e.target.value || undefined } })} />
            )}
            {r.trigger === 'date_reached' && (
              <AddonInputNumber min={-365} max={365} value={r.condition.offsetDays ?? 0} onChange={(v) => setR({ ...r, condition: { ...r.condition, offsetDays: v ?? 0 } })} addonAfter={t('lists.rules.offsetDays')} />
            )}
          </Space>
        )}
        <Form.Item label={t('lists.rules.then')} style={{ marginTop: 12 }}>
          <Radio.Group value={r.action} onChange={(e) => setR({ ...r, action: e.target.value as RuleAction })}>
            <Radio value="notify">{t('lists.rules.actions.notify')}</Radio>
            <Radio value="set_value" disabled={r.trigger === 'item_deleted' || r.trigger === 'date_reached'}>{t('lists.rules.actions.set_value')}</Radio>
          </Radio.Group>
        </Form.Item>
        {r.action === 'notify' ? (
          <>
            <Form.Item label={t('lists.rules.people')}><UserPicker value={r.recipients.userIds ?? []} onChange={(userIds) => setR({ ...r, recipients: { ...r.recipients, userIds } })} /></Form.Item>
            <Form.Item label={t('lists.rules.personColumn')}>
              <Select allowClear value={r.recipients.personColumn} onChange={(personColumn) => setR({ ...r, recipients: { ...r.recipients, personColumn } })}
                options={columns.filter((c) => c.type === 'person').map((c) => ({ value: c.key, label: c.name }))} />
            </Form.Item>
            <Checkbox checked={!!r.recipients.email} onChange={(e) => setR({ ...r, recipients: { ...r.recipients, email: e.target.checked } })}>{t('lists.rules.email')}</Checkbox>
          </>
        ) : (
          <Space wrap>
            <Select style={{ width: 200 }} value={r.recipients.column} onChange={(column) => setR({ ...r, recipients: { ...r.recipients, column } })} options={writable} aria-label={t('lists.rules.column')} />
            <Input style={{ width: 220 }} placeholder={t('lists.rules.value')} value={r.recipients.value == null ? '' : String(r.recipients.value)}
              onChange={(e) => {
                const col = columns.find((c) => c.key === r.recipients.column)
                const raw = e.target.value
                const value = col?.type === 'boolean' ? /^(true|1|yes|có)$/i.test(raw) : col && ['number', 'currency', 'rating'].includes(col.type) && raw !== '' ? Number(raw) : raw
                setR({ ...r, recipients: { ...r.recipients, value } })
              }} />
          </Space>
        )}
      </Form>
    </Modal>
  )
}

function Rules({ list }: { list: SiteListInfo }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const rules = useQuery({ queryKey: listKeys.rules(list.id), queryFn: () => listRules(list.id) })
  const columns = useQuery({ queryKey: listKeys.columns(list.id), queryFn: () => listColumns(list.id) })
  const [editing, setEditing] = useState<ListRule | 'new' | null>(null)
  const remove = useApiMutation((id: string) => deleteRule(list.id, id), { onSuccess: () => void qc.invalidateQueries({ queryKey: listKeys.rules(list.id) }) })
  const toggle = useApiMutation((r: ListRule) => saveRule(list.id, { ...r, enabled: !r.enabled }, r.id), { onSuccess: () => void qc.invalidateQueries({ queryKey: listKeys.rules(list.id) }) })
  return (
    <>
      <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing('new')} style={{ marginBottom: 12 }}>{t('lists.rules.add')}</Button>
      <Table<ListRule>
        rowKey="id"
        size="small"
        dataSource={rules.data ?? []}
        pagination={false}
        columns={[
          { title: t('lists.rules.name'), render: (_, r) => <Space>{r.name || t(`lists.rules.triggers.${r.trigger}`)}{r.personal && <Tag>{t('lists.rules.personalTag')}</Tag>}</Space> },
          { title: t('lists.rules.then'), render: (_, r) => t(`lists.rules.actions.${r.action}`) },
          { title: t('lists.rules.enabled'), render: (_, r) => <Switch size="small" checked={r.enabled} onChange={() => toggle.mutate(r)} aria-label={t('lists.rules.enabled')} /> },
          {
            key: 'a',
            render: (_, r) => (
              <Space>
                {!r.personal && <Button size="small" icon={<EditOutlined />} aria-label={t('common.edit')} onClick={() => setEditing(r)} />}
                <Popconfirm title={t('lists.rules.deleteConfirm')} onConfirm={() => remove.mutate(r.id)}><Button size="small" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} /></Popconfirm>
              </Space>
            ),
          },
        ]}
      />
      {editing && columns.data && <RuleEditor list={list} columns={columns.data} rule={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  )
}

function Sharing({ list }: { list: SiteListInfo }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const toggle = useApiMutation((enabled: boolean) => setFormLink(list.id, enabled), { onSuccess: () => void qc.invalidateQueries({ queryKey: listKeys.list(list.id) }) })
  const url = list.settings.formToken ? `${window.location.origin}/forms/${list.settings.formToken}` : null
  return (
    <Space orientation="vertical" style={{ maxWidth: 720 }}>
      <Typography.Paragraph>{t('lists.share.explain')}</Typography.Paragraph>
      <Space>
        <Switch checked={!!url} loading={toggle.isPending} onChange={(on) => toggle.mutate(on)} aria-label={t('lists.share.toggle')} />
        <Typography.Text>{url ? t('lists.share.on') : t('lists.share.off')}</Typography.Text>
      </Space>
      {url && (
        <Space.Compact style={{ width: '100%' }}>
          <Input readOnly value={url} aria-label={t('lists.share.link')} />
          <Button icon={<CopyOutlined />} onClick={() => void navigator.clipboard.writeText(url).then(() => message.success(t('lists.item.linkCopied')))}>{t('lists.share.copy')}</Button>
        </Space.Compact>
      )}
    </Space>
  )
}

function RecycleBin({ list }: { list: SiteListInfo }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const items = useQuery({ queryKey: ['lists', list.id, 'deleted'], queryFn: () => deletedItems(list.id) })
  const restore = useApiMutation((ids: string[]) => restoreItems(list.id, ids), { successMessage: t('lists.restored'), onSuccess: () => void qc.invalidateQueries({ queryKey: ['lists', list.id] }) })
  return (
    <Table
      rowKey="id"
      size="small"
      loading={items.isLoading}
      dataSource={items.data ?? []}
      pagination={{ pageSize: 50 }}
      locale={{ emptyText: t('lists.recycle.empty') }}
      columns={[
        { title: 'ID', dataIndex: 'number', width: 80 },
        { title: t('lists.recycle.title'), dataIndex: 'title' },
        { title: t('lists.recycle.by'), render: (_, r) => r.deletedBy?.name },
        { title: t('lists.recycle.at'), dataIndex: 'deletedAt', render: (v: string) => formatDateTime(v) },
        { key: 'a', render: (_, r) => <Button size="small" onClick={() => restore.mutate([r.id])}>{t('pages.restore')}</Button> },
      ]}
    />
  )
}

/** "Cài đặt danh sách" (spec 6.4): general settings, columns, views, form, rules, sharing the form, permissions, recycle bin. */
export default function ListSettingsScreen({ site, listId }: { site: Site; listId: string }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const list = useQuery({ queryKey: listKeys.list(listId), queryFn: () => getList(listId) })
  const remove = useApiMutation(() => deleteList(listId), { successMessage: t('lists.settings.deleted'), onSuccess: () => navigate(site.isPersonal ? '/lists' : `/sites/${site.alias}/contents`) })
  if (!list.data) return <Spin />
  const l = list.data
  return (
    <Space orientation="vertical" style={{ width: '100%' }} size={12}>
      <Space wrap style={{ width: '100%', justifyContent: 'space-between' }}>
        <Typography.Title level={3} style={{ margin: 0 }}>
          <Link to={`/sites/${site.alias}/lists/${listId}`}>{l.title}</Link> · {t('lists.settings.title')}
        </Typography.Title>
        {l.rights.manage && (
          <Popconfirm title={t('lists.settings.deleteConfirm')} onConfirm={() => remove.mutate()}>
            <Button danger icon={<DeleteOutlined />}>{t('lists.settings.delete')}</Button>
          </Popconfirm>
        )}
      </Space>
      <Tabs
        items={[
          { key: 'general', label: t('lists.settings.general'), children: <General key={l.updatedAt ?? ''} list={l} /> },
          { key: 'columns', label: t('lists.settings.columns'), children: <Columns list={l} /> },
          { key: 'types', label: t('taxonomy.contentTypes'), children: <ContainerContentTypes containerId={l.id} kind="list" siteId={l.siteId} /> },
          { key: 'views', label: t('lists.settings.views'), children: <Views list={l} /> },
          { key: 'form', label: t('lists.settings.form'), children: <FormDesigner list={l} /> },
          { key: 'rules', label: t('lists.settings.rules'), children: <Rules list={l} /> },
          { key: 'share', label: t('lists.settings.share'), children: <Sharing list={l} /> },
          ...(l.rights.managePermissions ? [{ key: 'perm', label: t('lists.settings.permissions'), children: <PeopleAccessTab itemId={l.id} /> }] : []),
          { key: 'recycle', label: t('lists.settings.recycle'), children: <RecycleBin list={l} /> },
        ]}
      />
    </Space>
  )
}

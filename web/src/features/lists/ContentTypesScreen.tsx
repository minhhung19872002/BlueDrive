import { useState } from 'react'
import { App, Button, Card, Checkbox, Form, Input, Modal, Popconfirm, Select, Space, Table, Tag, Typography } from 'antd'
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import type { ColumnType } from '@/api/lists'
import {
  attachContentType, deleteContentType, detachContentType, linkedContentTypes, listContentTypes, publishContentType, saveContentType, termStore,
  type ContentType, type CtColumn,
} from '@/api/taxonomy'
import { useApiMutation } from '@/hooks/useApiMutation'

const CT_TYPES: ColumnType[] = ['text', 'multiline_text', 'number', 'currency', 'date_time', 'boolean', 'choice', 'multi_choice', 'person', 'link', 'term', 'calculated']
const RESULT_TYPES: ColumnType[] = ['text', 'number', 'currency', 'date_time', 'boolean']

function ColumnRows({ value, onChange, siteId }: { value: CtColumn[]; onChange: (v: CtColumn[]) => void; siteId?: string }) {
  const { t } = useTranslation()
  const sets = useQuery({ queryKey: ['term-store', siteId], queryFn: () => termStore(siteId) })
  const setOptions = (sets.data ?? []).flatMap((g) => g.sets.map((s) => ({ value: s.id, label: `${g.name} › ${s.name}` })))
  const set = (i: number, patch: Partial<CtColumn>) => onChange(value.map((c, j) => (j === i ? { ...c, ...patch } : c)))
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      {value.map((c, i) => (
        <Space key={i} wrap>
          <Input style={{ width: 170 }} placeholder={t('lists.columns.name')} value={c.name} onChange={(e) => set(i, { name: e.target.value })} aria-label={t('lists.columns.name')} />
          <Input style={{ width: 120 }} placeholder="key" value={c.key} onChange={(e) => set(i, { key: e.target.value.toLowerCase() })} aria-label="key" />
          <Select style={{ width: 170 }} aria-label={t('lists.columns.type')} value={c.type} onChange={(type: ColumnType) => set(i, { type, ...(type === 'calculated' ? { resultType: c.resultType ?? 'number', required: false } : {}) })}
            options={CT_TYPES.map((x) => ({ value: x, label: t(`lists.types.${x}`) }))} />
          {c.type === 'calculated' && (
            <>
              <Input style={{ width: 240 }} placeholder="=[qty]*[price]" value={c.formula ?? ''} onChange={(e) => set(i, { formula: e.target.value })} aria-label={t('lists.columns.formula')} />
              <Select style={{ width: 150 }} value={c.resultType ?? 'number'} onChange={(resultType: ColumnType) => set(i, { resultType })} aria-label={t('lists.columns.resultType')}
                options={RESULT_TYPES.map((x) => ({ value: x, label: t(`lists.types.${x}`) }))} />
            </>
          )}
          {(c.type === 'choice' || c.type === 'multi_choice') && <Select mode="tags" style={{ width: 220 }} placeholder={t('lists.columns.choices')} value={c.choices ?? []} onChange={(choices) => set(i, { choices })} />}
          {c.type === 'term' && <Select style={{ width: 220 }} placeholder={t('lists.columns.termSet')} value={c.termSetId ?? undefined} onChange={(termSetId) => set(i, { termSetId })} options={setOptions} />}
          {c.type !== 'calculated' && <Checkbox checked={!!c.required} onChange={(e) => set(i, { required: e.target.checked })}>{t('lists.columns.required')}</Checkbox>}
          <Button type="text" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} onClick={() => onChange(value.filter((_, j) => j !== i))} />
        </Space>
      ))}
      <Button icon={<PlusOutlined />} onClick={() => onChange([...value, { key: '', name: '', type: 'text' }])}>{t('lists.columns.add')}</Button>
    </Space>
  )
}

function TypeEditor({ type, scope, scopeId, all, onClose }: { type: ContentType | null; scope: 'tenant' | 'hub' | 'site'; scopeId?: string; all: ContentType[]; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [name, setName] = useState(type?.name ?? '')
  const [description, setDescription] = useState(type?.description ?? '')
  const [parentId, setParentId] = useState<string | null>(type?.parentId ?? null)
  const [columns, setColumns] = useState<CtColumn[]>(type?.columns ?? [])
  const save = useApiMutation(() => saveContentType({ scope: type?.scope ?? scope, scopeId: type?.scopeId ?? scopeId ?? null, parentId, name, description, columns, documentTemplateFileId: type?.documentTemplateFileId ?? null }, type?.id), {
    successMessage: t('taxonomy.saved'),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['content-types'] }); onClose() },
  })
  return (
    <Modal open width={900} title={type ? t('taxonomy.editType') : t('taxonomy.addType')} onCancel={onClose} onOk={() => save.mutate()} confirmLoading={save.isPending} okButtonProps={{ disabled: !name.trim() }}>
      <Form layout="vertical">
        <Form.Item label={t('taxonomy.name')} required><Input value={name} maxLength={255} onChange={(e) => setName(e.target.value)} aria-label={t('taxonomy.name')} /></Form.Item>
        <Form.Item label={t('lists.columns.description')}><Input.TextArea rows={2} value={description ?? ''} onChange={(e) => setDescription(e.target.value)} aria-label={t('lists.columns.description')} /></Form.Item>
        <Form.Item label={t('taxonomy.parentType')} extra={t('taxonomy.parentTypeHint')}>
          <Select allowClear value={parentId ?? undefined} onChange={(v) => setParentId(v ?? null)} options={all.filter((x) => x.id !== type?.id).map((x) => ({ value: x.id, label: `${x.name} (${t(`taxonomy.scopes.${x.scope}`)})` }))} />
        </Form.Item>
        {type && type.inheritedColumns.length > 0 && (
          <Typography.Paragraph type="secondary">{t('taxonomy.inherited')}: {type.inheritedColumns.map((c) => c.name).join(', ')}</Typography.Paragraph>
        )}
        <Form.Item label={t('taxonomy.ownColumns')}><ColumnRows value={columns} onChange={setColumns} siteId={scope === 'site' ? scopeId : undefined} /></Form.Item>
      </Form>
    </Modal>
  )
}

/** Content types of a scope (spec 6.6): the organisation's (site administrators) or a site's own. Organisation types are published on purpose. */
export default function ContentTypesScreen({ scope = 'tenant', siteId }: { scope?: 'tenant' | 'site'; siteId?: string }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const types = useQuery({ queryKey: ['content-types', siteId ?? 'tenant'], queryFn: () => listContentTypes(siteId) })
  const [editing, setEditing] = useState<ContentType | 'new' | null>(null)
  const publish = useApiMutation((id: string) => publishContentType(id), {
    onSuccess: (pending) => { message.success(t('taxonomy.published', { count: pending })); void qc.invalidateQueries({ queryKey: ['content-types'] }) },
  })
  const remove = useApiMutation((id: string) => deleteContentType(id), { onSuccess: () => void qc.invalidateQueries({ queryKey: ['content-types'] }) })
  const all = types.data ?? []
  const shown = scope === 'site' ? all : all.filter((x) => x.scope === 'tenant')
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      {scope === 'tenant' && <Typography.Title level={3} style={{ margin: 0 }}>{t('taxonomy.contentTypes')}</Typography.Title>}
      <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing('new')}>{t('taxonomy.addType')}</Button>
      <Table<ContentType>
        rowKey="id"
        size="small"
        loading={types.isLoading}
        dataSource={shown}
        pagination={false}
        scroll={{ x: 640 }}
        columns={[
          { title: t('taxonomy.name'), dataIndex: 'name', render: (v: string, r) => <Space>{v}<Tag>{t(`taxonomy.scopes.${r.scope}`)}</Tag></Space> },
          { title: t('taxonomy.columnsCount'), render: (_, r) => r.inheritedColumns.length + r.columns.length },
          { title: t('taxonomy.version'), render: (_, r) => (r.publishedVersion < r.version ? <Tag color="orange">{t('taxonomy.unpublished', { v: r.version })}</Tag> : `v${r.publishedVersion}`) },
          {
            key: 'a',
            render: (_, r) => r.canEdit && (
              <Space>
                <Button size="small" onClick={() => setEditing(r)}>{t('common.edit')}</Button>
                {r.scope !== 'site' && r.publishedVersion < r.version && <Button size="small" type="primary" loading={publish.isPending} onClick={() => publish.mutate(r.id)}>{t('taxonomy.publish')}</Button>}
                <Popconfirm title={t('taxonomy.deleteTypeConfirm')} onConfirm={() => remove.mutate(r.id)}><Button size="small" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} /></Popconfirm>
              </Space>
            ),
          },
        ]}
      />
      {editing && <TypeEditor type={editing === 'new' ? null : editing} scope={scope} scopeId={siteId} all={all} onClose={() => setEditing(null)} />}
    </Space>
  )
}

/** Content types used by a list or a library (attach, default, detach). */
export function ContainerContentTypes({ containerId, kind, workspaceId, siteId }: { containerId: string; kind: 'list' | 'library'; workspaceId?: string; siteId: string }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const linked = useQuery({ queryKey: ['content-type-links', containerId], queryFn: () => linkedContentTypes(containerId, kind, workspaceId) })
  const available = useQuery({ queryKey: ['content-types', siteId], queryFn: () => listContentTypes(siteId) })
  const [choice, setChoice] = useState<string>()
  const attach = useApiMutation(() => attachContentType(containerId, { contentTypeId: choice!, kind, workspaceId }), {
    onSuccess: (note) => {
      if (note) message.warning(note)
      else message.success(t('taxonomy.saved'))
      setChoice(undefined)
      void qc.invalidateQueries({ queryKey: ['content-type-links', containerId] })
      void qc.invalidateQueries({ queryKey: ['lists'] })
    },
  })
  const detach = useApiMutation((id: string) => detachContentType(containerId, id), { onSuccess: () => void qc.invalidateQueries({ queryKey: ['content-type-links', containerId] }) })
  const used = new Set((linked.data ?? []).map((l) => l.contentTypeId))
  return (
    <Card size="small" title={t('taxonomy.contentTypes')}>
      <Space orientation="vertical" style={{ width: '100%' }}>
        {(linked.data ?? []).map((l) => (
          <Space key={l.contentTypeId}>
            <b>{l.name}</b>
            {l.isDefault && <Tag color="blue">{t('lists.views.defaultTag')}</Tag>}
            {l.syncedVersion < l.publishedVersion && <Tag color="orange">{t('taxonomy.syncPending')}</Tag>}
            <Popconfirm title={t('taxonomy.detachConfirm')} onConfirm={() => detach.mutate(l.contentTypeId)}><Button size="small" type="link" danger>{t('taxonomy.detach')}</Button></Popconfirm>
          </Space>
        ))}
        <Space>
          <Select style={{ width: 280 }} value={choice} onChange={setChoice} placeholder={t('taxonomy.chooseType')}
            options={(available.data ?? []).filter((x) => !used.has(x.id) && x.publishedVersion > 0).map((x) => ({ value: x.id, label: `${x.name} (${t(`taxonomy.scopes.${x.scope}`)})` }))} />
          <Button disabled={!choice} loading={attach.isPending} onClick={() => attach.mutate()}>{t('taxonomy.attach')}</Button>
        </Space>
        <Typography.Text type="secondary">{t('taxonomy.attachHint')}</Typography.Text>
      </Space>
    </Card>
  )
}

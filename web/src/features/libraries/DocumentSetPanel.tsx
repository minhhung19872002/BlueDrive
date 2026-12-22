import { useState } from 'react'
import { Button, Checkbox, Drawer, Form, Input, Modal, Popconfirm, Space, Table, Tag, Typography } from 'antd'
import { EditOutlined, HistoryOutlined, SnippetsOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import {
  captureDocumentSet,
  createDocumentSet,
  getDocumentSet,
  getDocumentSetVersion,
  removeDocumentSet,
  restoreDocumentSet,
  saveDocumentSet,
  type DocumentSet,
  type DocumentSetFile,
  type DocumentSetVersion,
} from '@/api/documentSets'
import type { ColumnValue } from '@/api/libraries'
import { qk } from '@/api/queryKeys'
import { useApiMutation } from '@/hooks/useApiMutation'
import { getMessage } from '@/utils/antdStatic'
import { formatDateTime } from '@/utils/format'
import { ColumnValueInput } from './ColumnValueInput'
import { columnText } from './columnText'

const refresh = [qk.drive, ['document-set'], ['library-items'], ['file-columns']]

export function CreateDocumentSetModal({ workspaceId, folderId, onClose, onCreated }: { workspaceId: string; folderId: string | null; onClose: () => void; onCreated: (id: string) => void }) {
  const { t } = useTranslation()
  const [form] = Form.useForm<{ name: string; description?: string }>()
  const create = useApiMutation((v: { name: string; description?: string }) => createDocumentSet(workspaceId, folderId, v.name, v.description ?? null), {
    invalidate: refresh,
    onSuccess: (item) => {
      onClose()
      onCreated(item.id)
    },
  })
  return (
    <Modal open title={t('documentSet.new')} okText={t('drive.create')} okButtonProps={{ loading: create.isPending }} onOk={() => form.submit()} onCancel={onClose} destroyOnHidden>
      <Typography.Paragraph type="secondary">{t('documentSet.hint')}</Typography.Paragraph>
      <Form form={form} layout="vertical" onFinish={(v) => create.mutate(v)}>
        <Form.Item name="name" label={t('documentSet.name')} rules={[{ required: true, whitespace: true }]}>
          <Input maxLength={200} />
        </Form.Item>
        <Form.Item name="description" label={t('documentSet.description')}>
          <Input.TextArea rows={3} maxLength={2000} />
        </Form.Item>
      </Form>
    </Modal>
  )
}

function EditModal({ set, onClose }: { set: DocumentSet; onClose: () => void }) {
  const { t } = useTranslation()
  const [description, setDescription] = useState(set.description ?? '')
  const [shared, setShared] = useState<Record<string, ColumnValue>>(() => Object.fromEntries(set.columns.filter((c) => c.shared).map((c) => [c.column.key, c.value])))
  const save = useApiMutation(() => saveDocumentSet(set.id, description.trim() || null, shared), { invalidate: refresh, successMessage: t('documentSet.saved'), onSuccess: onClose })
  const remove = useApiMutation(() => removeDocumentSet(set.id), { invalidate: refresh, onSuccess: onClose })
  // A column without duplicates can't have one value for all files.
  const columns = set.columns.filter((c) => !c.column.unique)
  return (
    <Modal
      open
      title={t('documentSet.edit')}
      onCancel={onClose}
      footer={
        <Space wrap style={{ width: '100%', justifyContent: 'space-between' }}>
          <Popconfirm title={t('documentSet.removeConfirm')} onConfirm={() => remove.mutate(undefined)}>
            <Button danger loading={remove.isPending}>
              {t('documentSet.remove')}
            </Button>
          </Popconfirm>
          <Space>
            <Button onClick={onClose}>{t('common.cancel')}</Button>
            <Button type="primary" loading={save.isPending} onClick={() => save.mutate(undefined)}>
              {t('common.save')}
            </Button>
          </Space>
        </Space>
      }
    >
      <Form layout="vertical">
        <Form.Item label={t('documentSet.description')} htmlFor="document-set-description">
          <Input.TextArea id="document-set-description" rows={3} maxLength={2000} value={description} onChange={(e) => setDescription(e.target.value)} />
        </Form.Item>
        <Typography.Title level={5}>{t('documentSet.shared')}</Typography.Title>
        <Typography.Paragraph type="secondary">{columns.length > 0 ? t('documentSet.sharedHint') : t('documentSet.noColumns')}</Typography.Paragraph>
        {columns.map(({ column, value }) => {
          const on = column.key in shared
          return (
            <div key={column.key} style={{ marginBottom: 12 }}>
              <Checkbox
                checked={on}
                onChange={(e) =>
                  setShared((s) => (e.target.checked ? { ...s, [column.key]: value } : Object.fromEntries(Object.entries(s).filter(([k]) => k !== column.key))))
                }
              >
                {column.name}
              </Checkbox>
              {on && <ColumnValueInput column={column} value={shared[column.key] ?? null} onChange={(v) => setShared((s) => ({ ...s, [column.key]: v }))} />}
            </div>
          )
        })}
      </Form>
    </Modal>
  )
}

function VersionFiles({ set, version }: { set: DocumentSet; version: DocumentSetVersion }) {
  const { t } = useTranslation()
  const files = useQuery({ queryKey: ['document-set', set.id, version.id], queryFn: () => getDocumentSetVersion(set.id, version.id) })
  return (
    <Table<DocumentSetFile>
      rowKey="fileId"
      size="small"
      loading={files.isLoading}
      dataSource={files.data ?? []}
      pagination={{ pageSize: 20, hideOnSinglePage: true, showSizeChanger: false }}
      scroll={{ x: 'max-content' }}
      columns={[
        {
          title: t('documentSet.file'),
          key: 'name',
          render: (_, f) => (
            <Typography.Text ellipsis={{ tooltip: true }} style={{ maxWidth: 260 }}>
              {f.path ? `${f.path}/${f.name}` : f.name}
            </Typography.Text>
          ),
        },
        {
          title: t('common.status'),
          dataIndex: 'state',
          render: (s: DocumentSetFile['state']) => <Tag color={s === 'same' ? 'green' : s === 'changed' ? 'blue' : 'orange'}>{t(`documentSet.state.${s}`)}</Tag>,
        },
      ]}
    />
  )
}

function VersionsDrawer({ set, onClose }: { set: DocumentSet; onClose: () => void }) {
  const { t } = useTranslation()
  const [comment, setComment] = useState('')
  const capture = useApiMutation(() => captureDocumentSet(set.id, comment.trim() || null), {
    invalidate: [['document-set']],
    successMessage: ({ number }) => t('documentSet.captured', { number }),
    onSuccess: () => setComment(''),
  })
  const restore = useApiMutation((v: DocumentSetVersion) => restoreDocumentSet(set.id, v.id), {
    invalidate: refresh,
    onSuccess: ({ restored, skipped }) => {
      const done = t('documentSet.restored', { count: restored })
      if (skipped.length === 0) void getMessage().success(done)
      else void getMessage().warning(`${done} ${t('documentSet.skipped', { names: skipped.slice(0, 5).join(', '), count: skipped.length })}`, 8)
    },
  })
  return (
    <Drawer open title={t('documentSet.versions')} size={560} onClose={onClose}>
      {set.canEdit && (
        <Space.Compact style={{ width: '100%', marginBottom: 16 }}>
          <Input value={comment} maxLength={500} placeholder={t('documentSet.comment')} aria-label={t('documentSet.comment')} onChange={(e) => setComment(e.target.value)} onPressEnter={() => capture.mutate(undefined)} />
          <Button type="primary" loading={capture.isPending} onClick={() => capture.mutate(undefined)}>
            {t('documentSet.capture')}
          </Button>
        </Space.Compact>
      )}
      <Typography.Paragraph type="secondary">{t('documentSet.versionsHint')}</Typography.Paragraph>
      <Table<DocumentSetVersion>
        rowKey="id"
        size="small"
        dataSource={set.versions}
        pagination={{ pageSize: 20, hideOnSinglePage: true, showSizeChanger: false }}
        scroll={{ x: 'max-content' }}
        locale={{ emptyText: t('documentSet.noVersions') }}
        expandable={{ expandedRowRender: (v) => <VersionFiles set={set} version={v} /> }}
        columns={[
          { title: t('documentSet.version'), dataIndex: 'number' },
          {
            title: t('documentSet.captureInfo'),
            key: 'info',
            render: (_, v) => (
              <div style={{ maxWidth: 260 }}>
                {v.comment && <Typography.Paragraph style={{ margin: 0 }}>{v.comment}</Typography.Paragraph>}
                <Typography.Text type="secondary">{`${v.createdByName ?? '—'} · ${formatDateTime(v.createdAt)} · ${t('documentSet.files', { count: v.fileCount })}`}</Typography.Text>
              </div>
            ),
          },
          {
            title: '',
            key: 'restore',
            render: (_, v) =>
              set.canEdit && (
                <Popconfirm title={t('documentSet.restoreConfirm', { number: v.number })} onConfirm={() => restore.mutate(v)}>
                  <Button size="small" loading={restore.isPending && restore.variables?.id === v.id}>
                    {t('documentSet.restore')}
                  </Button>
                </Popconfirm>
              ),
          },
        ]}
      />
    </Drawer>
  )
}

/** The top of a document set's folder: what it is about, the values all its files share, its versions. */
export default function DocumentSetPanel({ folderId }: { folderId: string }) {
  const { t } = useTranslation()
  const query = useQuery({ queryKey: ['document-set', folderId], queryFn: () => getDocumentSet(folderId) })
  const [open, setOpen] = useState<'edit' | 'versions' | null>(null)
  const set = query.data
  if (!set) return null
  const shared = set.columns.filter((c) => c.shared)
  return (
    <section className="bd-document-set" aria-label={t('documentSet.title')}>
      <div className="bd-document-set-head">
        <Typography.Text strong>
          <SnippetsOutlined /> {t('documentSet.title')}
        </Typography.Text>
        <Space wrap size={8}>
          {set.canEdit && (
            <Button size="small" icon={<EditOutlined />} onClick={() => setOpen('edit')}>
              {t('documentSet.edit')}
            </Button>
          )}
          <Button size="small" icon={<HistoryOutlined />} onClick={() => setOpen('versions')}>
            {t('documentSet.versions')}
          </Button>
        </Space>
      </div>
      {set.description && <Typography.Paragraph style={{ margin: '8px 0 0', whiteSpace: 'pre-wrap' }}>{set.description}</Typography.Paragraph>}
      {shared.length > 0 && (
        <dl className="bd-document-set-values">
          {shared.map(({ column, value }) => (
            <div key={column.key}>
              <dt>{column.name}</dt>
              <dd>{columnText(column, value, t('common.yes'), t('common.no')) || '—'}</dd>
            </div>
          ))}
        </dl>
      )}
      {open === 'edit' && <EditModal set={set} onClose={() => setOpen(null)} />}
      {open === 'versions' && <VersionsDrawer set={set} onClose={() => setOpen(null)} />}
    </section>
  )
}

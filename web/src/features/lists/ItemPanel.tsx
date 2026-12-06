import { useMemo, useState } from 'react'
import { App, Alert, Button, Drawer, Form, Input, Popconfirm, Select, Space, Table, Tabs, Tag, Typography, Upload } from 'antd'
import SimpleList from '@/components/SimpleList'
import { CheckOutlined, CloseOutlined, DeleteOutlined, DownloadOutlined, LinkOutlined, PaperClipOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import {
  addAttachment, addItemComment, createItem, decideItem, deleteAttachment, downloadAttachment, evaluateForm, getItem, itemAttachments, itemComments,
  itemVersions, listKeys, restoreItemVersion, updateItem,
  type FormLayout, type ListColumn, type ListItem, type SiteListInfo,
} from '@/api/lists'
import { lookupUsers } from '@/api/users'
import { useApiMutation } from '@/hooks/useApiMutation'
import { useDebouncedValue } from '@/hooks/useDebouncedValue'
import { formatBytes, formatDateTime } from '@/utils/format'
import FieldInput, { type FieldEnv } from './FieldInput'
import { displayValue, formSections, itemTitle } from './listDisplay'

type Values = Record<string, unknown>

function ItemForm({ list, columns, layout, values, onChange, env }: {
  list: SiteListInfo
  columns: ListColumn[]
  layout: FormLayout | null
  values: Values
  onChange: (v: Values) => void
  env: FieldEnv
}) {
  const { t } = useTranslation()
  const typed = useDebouncedValue(values, 300)
  // Show/hide formulas and calculated values come from the server's engine (the same as on save).
  const evaluation = useQuery({ queryKey: ['lists', list.id, 'form-eval', typed], queryFn: () => evaluateForm(list.id, typed), placeholderData: (p) => p })
  const sections = formSections(layout, columns, '')
  return (
    <Form layout="vertical">
      {layout?.header && <Alert type="info" showIcon={false} title={<span style={{ whiteSpace: 'pre-wrap' }}>{layout.header}</span>} style={{ marginBottom: 16 }} />}
      {sections.map((s, i) => (
        <fieldset key={i} className="bs-form-section">
          {s.title && <legend>{s.title}</legend>}
          {s.columns
            .filter((c) => evaluation.data?.visible[c.key] !== false)
            .map((c) => (
              <Form.Item key={c.key} label={c.name} required={c.required} extra={c.description ?? undefined}>
                <FieldInput
                  column={c}
                  value={c.type === 'calculated' ? evaluation.data?.calculated[c.key] ?? values[c.key] : values[c.key]}
                  onChange={(v) => onChange({ ...values, [c.key]: v })}
                  env={env}
                />
              </Form.Item>
            ))}
        </fieldset>
      ))}
      {layout?.footer && <Typography.Paragraph type="secondary" style={{ whiteSpace: 'pre-wrap' }}>{layout.footer}</Typography.Paragraph>}
      {columns.length === 0 && <Typography.Text type="secondary">{t('lists.item.noColumns')}</Typography.Text>}
    </Form>
  )
}

function Attachments({ item }: { item: ListItem }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const files = useQuery({ queryKey: ['list-items', item.id, 'attachments'], queryFn: () => itemAttachments(item.id) })
  const remove = useApiMutation((id: string) => deleteAttachment(item.id, id), { onSuccess: () => void qc.invalidateQueries({ queryKey: ['list-items', item.id] }) })
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      {item.canEdit && (
        <Upload
          showUploadList={false}
          beforeUpload={async (file) => {
            await addAttachment(item.id, file)
            void qc.invalidateQueries({ queryKey: ['list-items', item.id] })
            void qc.invalidateQueries({ queryKey: ['lists'] })
            return false
          }}
        >
          <Button icon={<PaperClipOutlined />}>{t('lists.item.attach')}</Button>
        </Upload>
      )}
      <SimpleList
        dataSource={files.data ?? []}
        locale={{ emptyText: t('lists.item.noAttachments') }}
        renderItem={(a) => (
          <SimpleList.Item
            actions={[
              <Button key="d" type="text" icon={<DownloadOutlined />} aria-label={t('lists.item.download')} onClick={() => void downloadAttachment(item.id, a)} />,
              ...(item.canEdit
                ? [<Popconfirm key="x" title={t('lists.item.deleteAttachment')} onConfirm={() => remove.mutate(a.id)}><Button type="text" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} /></Popconfirm>]
                : []),
            ]}
          >
            <SimpleList.Item.Meta title={a.fileName} description={`${formatBytes(a.sizeBytes)} · ${a.createdBy?.name ?? ''} · ${formatDateTime(a.createdAt)}`} />
          </SimpleList.Item>
        )}
      />
    </Space>
  )
}

function Comments({ item, enabled }: { item: ListItem; enabled: boolean }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [text, setText] = useState('')
  const [mentions, setMentions] = useState<string[]>([])
  const [q, setQ] = useState('')
  const term = useDebouncedValue(q)
  const people = useQuery({ queryKey: ['users', 'lookup', term], queryFn: () => lookupUsers(term, 20), enabled: term.length > 0 })
  const comments = useQuery({ queryKey: ['list-items', item.id, 'comments'], queryFn: () => itemComments(item.id) })
  const add = useApiMutation(() => addItemComment(item.id, text, mentions), {
    onSuccess: () => {
      setText('')
      setMentions([])
      void qc.invalidateQueries({ queryKey: ['list-items', item.id, 'comments'] })
    },
  })
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      {enabled ? (
        <>
          <Input.TextArea rows={3} maxLength={5000} value={text} onChange={(e) => setText(e.target.value)} placeholder={t('pages.comments.placeholder')} aria-label={t('pages.comments.placeholder')} />
          <Space wrap>
            <Select mode="multiple" style={{ minWidth: 240 }} placeholder={t('pages.comments.mention')} value={mentions} onChange={setMentions} filterOption={false} onSearch={setQ}
              options={(people.data ?? []).map((u) => ({ value: u.id, label: u.fullName }))} />
            <Button type="primary" disabled={!text.trim()} loading={add.isPending} onClick={() => add.mutate()}>
              {t('pages.comments.post')}
            </Button>
          </Space>
        </>
      ) : (
        <Typography.Text type="secondary">{t('lists.item.commentsOff')}</Typography.Text>
      )}
      <SimpleList
        dataSource={(comments.data ?? []).filter((c) => !c.isDeleted)}
        locale={{ emptyText: t('pages.comments.empty') }}
        renderItem={(c) => (
          <SimpleList.Item>
            <SimpleList.Item.Meta title={<Space><b>{c.authorName}</b><Typography.Text type="secondary">{formatDateTime(c.createdAt)}</Typography.Text></Space>} description={<span style={{ whiteSpace: 'pre-wrap' }}>{c.content}</span>} />
          </SimpleList.Item>
        )}
      />
    </Space>
  )
}

function History({ item, columns, page }: { item: ListItem; columns: ListColumn[]; page: { people: Record<string, string>; lookups: Record<string, Record<string, unknown>> } }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const versions = useQuery({ queryKey: ['list-items', item.id, 'versions'], queryFn: () => itemVersions(item.id) })
  const restore = useApiMutation((versionId: string) => restoreItemVersion(item.id, versionId), {
    successMessage: t('lists.item.versionRestored'),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['lists'] }).then(() => qc.invalidateQueries({ queryKey: ['list-items', item.id] })),
  })
  return (
    <Table
      rowKey="id"
      size="small"
      loading={versions.isLoading}
      dataSource={versions.data ?? []}
      pagination={false}
      scroll={{ x: 480 }}
      expandable={{
        expandedRowRender: (v) => (
          <dl className="bs-props">
            {columns.map((c) => (
              <div key={c.key}>
                <dt>{c.name}</dt>
                <dd>{displayValue(c, c.key, { ...item, values: v.values }, page, t) || '—'}</dd>
              </div>
            ))}
          </dl>
        ),
      }}
      columns={[
        { title: t('lists.item.version'), dataIndex: 'label', render: (v: string, r) => (r.current ? <Tag color="blue">{v}</Tag> : v) },
        { title: t('lists.item.modifiedBy'), render: (_, r) => r.modifiedBy?.name },
        { title: t('lists.item.modifiedAt'), dataIndex: 'modifiedAt', render: (v: string) => formatDateTime(v) },
        {
          key: 'a',
          render: (_, r) => !r.current && item.canEdit && (
            <Popconfirm title={t('lists.item.restoreVersion')} onConfirm={() => restore.mutate(r.id)}>
              <Button size="small">{t('pages.restore')}</Button>
            </Popconfirm>
          ),
        },
      ]}
    />
  )
}

/**
 * An item (spec 6.4.6): new or existing, its form, attachments, comments, versions, approval. A new item opens with the form only;
 * defaults are applied by the server.
 */
export default function ItemPanel({ list, columns, layout, itemId, env, onClose }: {
  list: SiteListInfo
  columns: ListColumn[]
  layout: FormLayout | null
  itemId: string | 'new'
  env: FieldEnv
  onClose: () => void
}) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const isNew = itemId === 'new'
  const loaded = useQuery({ queryKey: listKeys.item(itemId), queryFn: () => getItem(itemId), enabled: !isNew })
  const item = loaded.data?.items[0]
  const [edits, setEdits] = useState<Values>({})
  const values = useMemo(() => ({ ...(item?.values ?? {}), ...edits }), [item, edits])
  const pageEnv: FieldEnv = { ...env, people: { ...env.people, ...(loaded.data?.people ?? {}) }, lookups: { ...env.lookups, ...(loaded.data?.lookups ?? {}) } }
  const save = useApiMutation(() => (isNew ? createItem(list.id, edits) : updateItem(itemId, edits)), {
    successMessage: t('lists.item.saved'),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['lists'] })
      void qc.invalidateQueries({ queryKey: ['list-items'] })
      onClose()
    },
  })
  const decide = useApiMutation((approve: boolean) => decideItem(itemId, approve), {
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['lists'] })
      void qc.invalidateQueries({ queryKey: listKeys.item(itemId) })
    },
  })
  const editable = isNew ? list.rights.addItems : !!item?.canEdit
  const copyLink = () => {
    const url = `${window.location.origin}/sites/${list.siteAlias}/lists/${list.id}?item=${itemId}`
    void navigator.clipboard.writeText(url).then(() => message.success(t('lists.item.linkCopied')))
  }
  const form = <ItemForm list={list} columns={editable ? columns : []} layout={layout} values={values} onChange={(v) => setEdits(Object.fromEntries(Object.entries(v).filter(([k, x]) => JSON.stringify(x ?? null) !== JSON.stringify(item?.values[k] ?? null))))} env={pageEnv} />
  const readOnly = item && !editable && (
    <dl className="bs-props">
      {formSections(layout, columns, '').flatMap((s) => s.columns).map((c) => (
        <div key={c.key}>
          <dt>{c.name}</dt>
          <dd>{displayValue(c, c.key, item, loaded.data!, t) || '—'}</dd>
        </div>
      ))}
    </dl>
  )
  return (
    <Drawer
      open
      size={Math.min(640, window.innerWidth)}
      onClose={onClose}
      title={isNew ? t('lists.item.new') : item ? itemTitle(item) : t('common.loading')}
      extra={
        <Space>
          {!isNew && <Button icon={<LinkOutlined />} onClick={copyLink} aria-label={t('lists.item.copyLink')} />}
          {editable && (
            <Button type="primary" loading={save.isPending} disabled={Object.keys(edits).length === 0} onClick={() => save.mutate()}>
              {t('common.save')}
            </Button>
          )}
        </Space>
      }
    >
      {item && item.approvalStatus !== 'approved' && (
        <Alert
          type={item.approvalStatus === 'rejected' ? 'error' : 'warning'}
          title={t(`lists.approval.${item.approvalStatus}`)}
          style={{ marginBottom: 12 }}
          action={list.rights.approve && (
            <Space>
              <Button size="small" icon={<CheckOutlined />} onClick={() => decide.mutate(true)}>{t('lists.item.approve')}</Button>
              <Button size="small" danger icon={<CloseOutlined />} onClick={() => decide.mutate(false)}>{t('lists.item.reject')}</Button>
            </Space>
          )}
        />
      )}
      {isNew ? (
        form
      ) : (
        <Tabs
          items={[
            { key: 'details', label: t('lists.item.details'), children: editable ? form : readOnly },
            ...(list.settings.attachments && item ? [{ key: 'files', label: `${t('lists.item.attachments')} (${item.attachments})`, children: <Attachments item={item} /> }] : []),
            ...(item ? [{ key: 'comments', label: t('pages.comments.title'), children: <Comments item={item} enabled={list.settings.comments} /> }] : []),
            ...(item && list.settings.versioning ? [{ key: 'history', label: t('lists.item.history'), children: <History item={item} columns={columns} page={loaded.data!} /> }] : []),
          ]}
        />
      )}
    </Drawer>
  )
}

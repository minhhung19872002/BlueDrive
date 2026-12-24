import { useState } from 'react'
import { Alert, Button, Card, Checkbox, Drawer, Form, Input, InputNumber, Modal, Popconfirm, Progress, Select, Space, Statistic, Table, Tag, Typography } from 'antd'
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import {
  checkCloudConnection, createCloudMigration, deleteCloudConnection, exportCloudReport, listCloudConnections, listCloudMigrations, listCloudSharedDrives, removeCloudCredential,
  saveCloudConnection, startCloudMigration,
  type CloudConnection, type CloudCredential, type CloudMigration, type CloudProvider, type CloudRunResult, type CloudStatus,
} from '@/api/cloudMigration'
import { getErrorMessage } from '@/api/errors'
import PageHeader from '@/components/PageHeader'
import WorkspaceSelect from '@/features/ops/WorkspaceSelect'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatBytes, formatDateTime } from '@/utils/format'

const PROVIDERS: Record<CloudProvider, string> = { google: 'Google Workspace', dropbox: 'Dropbox', box: 'Box' }
const BUSY: CloudStatus[] = ['dry_running', 'running']
const COLORS: Record<CloudStatus, string> = { created: 'default', dry_running: 'processing', dry_run_done: 'cyan', running: 'processing', completed: 'green', failed: 'red' }
const FIELDS: Record<CloudProvider, (keyof CloudCredential)[]> = {
  google: ['serviceAccountJson', 'adminEmail'],
  dropbox: ['clientId', 'clientSecret', 'refreshToken', 'adminEmail'],
  box: ['clientId', 'clientSecret', 'enterpriseId'],
}
const SECRET: (keyof CloudCredential)[] = ['clientSecret', 'refreshToken']
const connectionsKey = ['cloud-migration', 'connections']
const migrationsKey = ['cloud-migration', 'migrations']

function ConnectionForm({ editing, onClose }: { editing: CloudConnection | 'new'; onClose: () => void }) {
  const { t } = useTranslation()
  const [form] = Form.useForm<{ name: string; provider: CloudProvider } & CloudCredential>()
  const existing = editing === 'new' ? null : editing
  const provider = Form.useWatch('provider', form) ?? existing?.provider ?? 'google'
  const save = useApiMutation(
    ({ name, provider: p, ...credential }: { name: string; provider: CloudProvider } & CloudCredential) =>
      saveCloudConnection(existing?.id ?? null, { name, provider: p, credential: existing && !Object.values(credential).some(Boolean) ? null : credential }),
    { successMessage: t('cloudMigration.saved'), invalidate: [connectionsKey], onSuccess: onClose },
  )
  return (
    <Modal open title={t(existing ? 'cloudMigration.editConnection' : 'cloudMigration.addConnection')} okText={t('common.save')} cancelText={t('common.cancel')} onCancel={onClose}
      onOk={() => form.submit()} confirmLoading={save.isPending}>
      <Form form={form} layout="vertical" initialValues={{ name: existing?.name ?? '', provider: existing?.provider ?? 'google' }} onFinish={(v) => save.mutate(v)}>
        <Form.Item name="provider" label={t('cloudMigration.provider')}>
          <Select disabled={!!existing} options={Object.entries(PROVIDERS).map(([value, label]) => ({ value, label }))} />
        </Form.Item>
        <Form.Item name="name" label={t('cloudMigration.name')} rules={[{ required: true, max: 200 }]}>
          <Input />
        </Form.Item>
        <Alert type="info" style={{ marginBottom: 16 }} title={t('cloudMigration.howTo')}
          description={<ol style={{ margin: 0, paddingInlineStart: 18, overflowWrap: 'anywhere' }}>{(['one', 'two', 'three'] as const).map((s) => <li key={s}>{t(`cloudMigration.steps.${provider}.${s}`)}</li>)}</ol>} />
        {existing && <Typography.Paragraph type="secondary">{t('cloudMigration.keepCredential')}</Typography.Paragraph>}
        {FIELDS[provider].map((f) => (
          <Form.Item key={`${provider}.${f}`} name={f} label={t(`cloudMigration.fields.${provider === 'dropbox' && f === 'clientId' ? 'appKey' : provider === 'dropbox' && f === 'clientSecret' ? 'appSecret' : f}`)}
            rules={[{ required: !existing && !(provider === 'google' && f === 'adminEmail') }]}>
            {f === 'serviceAccountJson' ? <Input.TextArea rows={4} autoComplete="off" spellCheck={false} placeholder='{ "type": "service_account", … }' />
              : SECRET.includes(f) ? <Input.Password autoComplete="new-password" /> : <Input autoComplete="off" />}
          </Form.Item>
        ))}
      </Form>
    </Modal>
  )
}

interface MigrationValues {
  connectionId: string
  name: string
  people?: string
  shared?: { drive?: string; space?: string }[]
  sharing: boolean
  versions: number | null
}

/** One person per line: their address at the source, and after "=" the one in BlueDrive when it differs. */
function people(text?: string) {
  return (text ?? '').split(/\r?\n/).map((l) => l.trim()).filter(Boolean).map((l) => {
    const [source, target] = l.split(/[=;,\t]/).map((s) => s.trim())
    return { source, shared: false, targetEmail: target || null }
  })
}

function MigrationForm({ connections, onClose }: { connections: CloudConnection[]; onClose: () => void }) {
  const { t } = useTranslation()
  const [form] = Form.useForm<MigrationValues>()
  const connectionId = Form.useWatch('connectionId', form) ?? connections[0]?.id
  const provider = connections.find((c) => c.id === connectionId)?.provider
  const drives = useQuery({ queryKey: ['cloud-migration', 'shared-drives', connectionId], queryFn: () => listCloudSharedDrives(connectionId), enabled: !!connectionId && provider !== 'box', retry: 0 })
  // Read here, not in the rows: a query read only inside Form.List does not redraw this form when its answer comes before the first row.
  const driveOptions = (drives.data ?? []).map((d) => ({ value: d.id, label: d.name }))
  const create = useApiMutation(
    (v: MigrationValues) => createCloudMigration({
      connectionId: v.connectionId, name: v.name, options: { sharing: v.sharing, versions: v.versions ?? 0 },
      mappings: [
        ...people(v.people),
        ...(v.shared ?? []).filter((s) => s.drive).map((s) => ({
          source: s.drive!, shared: true, sourceName: driveOptions.find((d) => d.value === s.drive)?.label ?? null, targetWorkspaceId: s.space ?? null,
        })),
      ],
    }),
    { successMessage: t('cloudMigration.created'), invalidate: [migrationsKey], onSuccess: onClose },
  )
  return (
    <Modal open title={t('cloudMigration.newMigration')} okText={t('cloudMigration.create')} cancelText={t('common.cancel')} onCancel={onClose} onOk={() => form.submit()} confirmLoading={create.isPending} width={640}>
      <Form form={form} layout="vertical" initialValues={{ connectionId: connections[0]?.id, name: '', sharing: true, versions: 0 }} onFinish={(v) => create.mutate(v)}>
        <Form.Item name="connectionId" label={t('cloudMigration.connection')} rules={[{ required: true }]}>
          <Select options={connections.map((c) => ({ value: c.id, label: `${c.name} (${PROVIDERS[c.provider]})` }))} onChange={() => form.setFieldValue('shared', [])} />
        </Form.Item>
        <Form.Item name="name" label={t('cloudMigration.name')} rules={[{ required: true, max: 200 }]}>
          <Input />
        </Form.Item>
        <Form.Item name="people" label={t('cloudMigration.people')} extra={t('cloudMigration.peopleHint')}>
          <Input.TextArea rows={4} placeholder={'lan@old-company.com\nminh@old-company.com = minh.tran@company.com'} />
        </Form.Item>
        {provider !== 'box' && (
          <Form.Item label={t('cloudMigration.shared')} extra={drives.isError ? getErrorMessage(drives.error) : t('cloudMigration.sharedHint')}>
            <Form.List name="shared">
              {(rows, { add, remove }) => (
                <Space orientation="vertical" style={{ width: '100%' }}>
                  {rows.map((r) => (
                    <div key={r.key} style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) minmax(0, 1fr) auto', gap: 8 }}>
                      <Form.Item name={[r.name, 'drive']} noStyle>
                        <Select aria-label={t('cloudMigration.shared')} placeholder={t('cloudMigration.pickDrive')} loading={drives.isFetching} showSearch={{ optionFilterProp: 'label' }}
                          options={driveOptions} />
                      </Form.Item>
                      <Form.Item name={[r.name, 'space']} noStyle>
                        <WorkspaceSelect placeholder={t('cloudMigration.pickSpace')} aria-label={t('cloudMigration.pickSpace')} />
                      </Form.Item>
                      <Button icon={<DeleteOutlined />} aria-label={t('common.delete')} onClick={() => remove(r.name)} />
                    </div>
                  ))}
                  <Button icon={<PlusOutlined />} onClick={() => add({})}>{t('cloudMigration.addShared')}</Button>
                </Space>
              )}
            </Form.List>
          </Form.Item>
        )}
        <Form.Item name="sharing" valuePropName="checked" extra={t('cloudMigration.sharingHint')}>
          <Checkbox>{t('cloudMigration.sharing')}</Checkbox>
        </Form.Item>
        <Form.Item name="versions" label={t('cloudMigration.olderVersions')} extra={provider === 'google' ? t('cloudMigration.googleVersionsHint') : undefined}>
          <InputNumber min={0} max={50} precision={0} />
        </Form.Item>
      </Form>
    </Modal>
  )
}

function Run({ title, run }: { title: string; run: CloudRunResult }) {
  const { t } = useTranslation()
  const stats = ['files', 'folders', 'bytes', 'updated', 'unchanged', 'shared', 'versions', 'renamed', 'skipped', 'failed'] as const
  return (
    <Card size="small" title={title} extra={formatDateTime(run.finishedAt)} style={{ marginBottom: 16 }}>
      <Space size="large" wrap style={{ marginBottom: 12 }}>
        {stats.map((k) => <Statistic key={k} title={t(`cloudMigration.stats.${k}`)} value={k === 'bytes' ? formatBytes(run.totals.bytes) : run.totals[k] ?? 0} />)}
      </Space>
      <Table
        rowKey="source" size="small" dataSource={run.sources} pagination={{ pageSize: 20, hideOnSinglePage: true }} scroll={{ x: 'max-content' }}
        columns={[
          { title: t('cloudMigration.source'), dataIndex: 'source' },
          { title: t('cloudMigration.target'), dataIndex: 'target' },
          { title: t('cloudMigration.stats.files'), render: (_, r) => r.stats.files + r.stats.updated },
          { title: t('cloudMigration.stats.failed'), render: (_, r) => (r.stats.failed > 0 ? <Tag color="red">{r.stats.failed}</Tag> : 0) },
        ]}
        expandable={{
          rowExpandable: (r) => r.problems.length > 0,
          expandedRowRender: (r) => <ul style={{ margin: 0, paddingInlineStart: 18, overflowWrap: 'anywhere' }}>{r.problems.map((p, i) => <li key={i}>{p}</li>)}</ul>,
        }}
      />
    </Card>
  )
}

/** SP-307: files of people and shared drives from Google Workspace, Dropbox and Box; nothing is changed at the source. */
export default function CloudMigrationPage() {
  const { t } = useTranslation()
  const connections = useQuery({ queryKey: connectionsKey, queryFn: listCloudConnections })
  const migrations = useQuery({
    queryKey: migrationsKey,
    queryFn: listCloudMigrations,
    refetchInterval: (q) => ((q.state.data ?? []).some((m) => BUSY.includes(m.status)) ? 4000 : false),
  })
  const [editing, setEditing] = useState<CloudConnection | 'new' | null>(null)
  const [creating, setCreating] = useState(false)
  const [reportId, setReportId] = useState<string | null>(null)
  const check = useApiMutation(checkCloudConnection, { invalidate: [connectionsKey] })
  const forget = useApiMutation(removeCloudCredential, { successMessage: t('cloudMigration.credentialRemoved'), invalidate: [connectionsKey] })
  const remove = useApiMutation(deleteCloudConnection, { invalidate: [connectionsKey] })
  const start = useApiMutation(({ id, dry }: { id: string; dry: boolean }) => startCloudMigration(id, dry), { successMessage: t('cloudMigration.started'), invalidate: [migrationsKey] })
  const exporting = useApiMutation(exportCloudReport)
  const usable = (connections.data ?? []).filter((c) => c.hasCredential)
  const report = migrations.data?.find((m) => m.id === reportId)
  return (
    <>
      <PageHeader title={t('menu.cloudMigration')} description={t('cloudMigration.hint')} />
      <Card size="small" title={t('cloudMigration.connections')} style={{ marginBottom: 16 }}
        extra={<Button icon={<PlusOutlined />} onClick={() => setEditing('new')}>{t('cloudMigration.addConnection')}</Button>}>
        <Table<CloudConnection>
          rowKey="id" size="small" loading={connections.isLoading} dataSource={connections.data ?? []} pagination={false} scroll={{ x: 'max-content' }}
          locale={{ emptyText: t('cloudMigration.noConnection') }}
          columns={[
            { title: t('cloudMigration.name'), dataIndex: 'name' },
            { title: t('cloudMigration.provider'), dataIndex: 'provider', render: (p: CloudProvider) => PROVIDERS[p] },
            { title: t('cloudMigration.account'), dataIndex: 'account' },
            {
              title: t('cloudMigration.state'),
              render: (_, c) => !c.hasCredential ? <Tag>{t('cloudMigration.noCredential')}</Tag>
                : c.checkError ? <Space orientation="vertical" size={0}><Tag color="red">{t('cloudMigration.checkFailed')}</Tag><Typography.Text type="secondary" style={{ maxWidth: 320, display: 'block', whiteSpace: 'normal' }}>{c.checkError}</Typography.Text></Space>
                  : c.checkedAt ? <Tag color="green">{t('cloudMigration.checkOk')}</Tag> : <Tag>{t('cloudMigration.notChecked')}</Tag>,
            },
            {
              title: '',
              render: (_, c) => (
                <Space size={8}>
                  <Button type="link" style={{ padding: 0 }} disabled={!c.hasCredential} loading={check.isPending && check.variables === c.id} onClick={() => check.mutate(c.id)}>{t('cloudMigration.check')}</Button>
                  <Button type="link" style={{ padding: 0 }} onClick={() => setEditing(c)}>{t('common.edit')}</Button>
                  {c.hasCredential && (
                    <Popconfirm title={t('cloudMigration.removeCredentialConfirm')} onConfirm={() => forget.mutate(c.id)}>
                      <Button type="link" style={{ padding: 0 }}>{t('cloudMigration.removeCredential')}</Button>
                    </Popconfirm>
                  )}
                  <Popconfirm title={t('cloudMigration.deleteConfirm')} onConfirm={() => remove.mutate(c.id)}>
                    <Button type="link" danger style={{ padding: 0 }}>{t('common.delete')}</Button>
                  </Popconfirm>
                </Space>
              ),
            },
          ]}
        />
      </Card>
      <Card size="small" title={t('cloudMigration.migrations')}
        extra={<Button type="primary" icon={<PlusOutlined />} disabled={usable.length === 0} onClick={() => setCreating(true)}>{t('cloudMigration.newMigration')}</Button>}>
        <Table<CloudMigration>
          rowKey="id" size="small" loading={migrations.isLoading} dataSource={migrations.data ?? []} scroll={{ x: 'max-content' }} pagination={{ pageSize: 20, hideOnSinglePage: true }}
          locale={{ emptyText: t('cloudMigration.noMigration') }}
          columns={[
            { title: t('cloudMigration.name'), dataIndex: 'name' },
            { title: t('cloudMigration.provider'), dataIndex: 'provider', render: (p: CloudProvider) => PROVIDERS[p] },
            { title: t('cloudMigration.scope'), render: (_, m) => t('cloudMigration.scopeSummary', { people: m.mappings.filter((x) => !x.shared).length, shared: m.mappings.filter((x) => x.shared).length }) },
            {
              title: t('cloudMigration.state'),
              render: (_, m) => (
                <Space orientation="vertical" size={0}>
                  <Tag color={COLORS[m.status]}>{t(`cloudMigration.statuses.${m.status}`)}</Tag>
                  {BUSY.includes(m.status) && <Progress percent={m.progress} size="small" style={{ width: 140 }} aria-label={t(`cloudMigration.statuses.${m.status}`)} />}
                  {m.error && <Typography.Text type="danger" style={{ maxWidth: 320, display: 'block', whiteSpace: 'normal' }}>{m.error}</Typography.Text>}
                </Space>
              ),
            },
            { title: t('cloudMigration.updated'), dataIndex: 'updatedAt', render: (v: string) => formatDateTime(v) },
            {
              title: '',
              render: (_, m) => {
                const busy = BUSY.includes(m.status)
                return (
                  <Space size={8}>
                    <Button type="link" style={{ padding: 0 }} disabled={busy} onClick={() => start.mutate({ id: m.id, dry: true })}>{t('cloudMigration.dryRun')}</Button>
                    <Popconfirm title={t(m.lastRun ? 'cloudMigration.againConfirm' : 'cloudMigration.runConfirm')} disabled={busy} onConfirm={() => start.mutate({ id: m.id, dry: false })}>
                      <Button type="link" style={{ padding: 0 }} disabled={busy}>{t(m.lastRun ? 'cloudMigration.again' : 'cloudMigration.run')}</Button>
                    </Popconfirm>
                    <Button type="link" style={{ padding: 0 }} disabled={!m.dryRun && !m.lastRun} onClick={() => setReportId(m.id)}>{t('cloudMigration.report')}</Button>
                  </Space>
                )
              },
            },
          ]}
        />
      </Card>
      {editing && <ConnectionForm editing={editing} onClose={() => setEditing(null)} />}
      {creating && <MigrationForm connections={usable} onClose={() => setCreating(false)} />}
      <Drawer open={!!report} onClose={() => setReportId(null)} title={report?.name} size="min(960px, 100vw)" destroyOnHidden
        extra={<Button loading={exporting.isPending} onClick={() => exporting.mutate(report!.id)}>{t('cloudMigration.export')}</Button>}>
        {report?.lastRun && <Run title={t('cloudMigration.lastRun')} run={report.lastRun} />}
        {report?.dryRun && <Run title={t('cloudMigration.lastDryRun')} run={report.dryRun} />}
      </Drawer>
    </>
  )
}

import { useState } from 'react'
import { Alert, Button, Card, DatePicker, Descriptions, Drawer, Form, Input, InputNumber, Modal, Popconfirm, Progress, Select, Space, Statistic, Switch, Table, Tag, Typography } from 'antd'
import { PlusOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import dayjs, { type Dayjs } from 'dayjs'
import {
  checkM365Connection, createM365Certificate, createM365Connection, downloadM365Certificate, createM365Migration, deleteM365Connection, dryRunM365Migration, exportM365Report, getM365Report,
  listM365Connections, listM365Migrations, removeM365Secret, runM365Migration, scanM365Migration, updateM365Connection,
  type M365Connection, type M365Migration, type M365RunResult, type M365Status,
} from '@/api/m365'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatBytes } from '@/utils/format'

const BUSY: M365Status[] = ['scanning', 'dry_running', 'running']
const COLORS: Record<M365Status, string> = {
  created: 'default', scanning: 'processing', scanned: 'blue', dry_running: 'processing', dry_run_done: 'cyan', running: 'processing', completed: 'green', failed: 'red',
}

interface ConnectionValues {
  name: string
  directoryId: string
  clientId: string
  secret?: string
  secretExpiresAt?: Dayjs | null
}

interface MigrationValues {
  connectionId: string
  name: string
  siteUrls?: string
  oneDrives?: string
  versions: number
  permissions: boolean
}

const lines = (text?: string) => (text ?? '').split(/\r?\n/).map((l) => l.trim()).filter((l) => l.length > 0)

/** Connection to a Microsoft 365 tenant (a read-only Entra application) — add, edit, check, forget the secret, delete. */
function Connections() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const connections = useQuery({ queryKey: ['m365', 'connections'], queryFn: listM365Connections })
  const [editing, setEditing] = useState<M365Connection | 'new' | null>(null)
  const [form] = Form.useForm<ConnectionValues>()
  const refresh = () => void qc.invalidateQueries({ queryKey: ['m365', 'connections'] })
  const save = useApiMutation(
    (v: ConnectionValues) => {
      const input = { name: v.name, directoryId: v.directoryId, clientId: v.clientId, secret: v.secret || null, secretExpiresAt: v.secretExpiresAt?.toISOString() ?? null }
      return editing && editing !== 'new' ? updateM365Connection(editing.id, input) : createM365Connection(input)
    },
    { successMessage: t('siteAdmin.saved'), onSuccess: () => { setEditing(null); refresh() } },
  )
  const check = useApiMutation((id: string) => checkM365Connection(id), { onSuccess: refresh })
  const forget = useApiMutation((id: string) => removeM365Secret(id), { successMessage: t('siteAdmin.m365.secretRemoved'), onSuccess: refresh })
  const remove = useApiMutation((id: string) => deleteM365Connection(id), { successMessage: t('siteAdmin.deleted'), onSuccess: refresh })
  const makeCertificate = useApiMutation((id: string) => createM365Certificate(id, 6), {
    successMessage: t('siteAdmin.m365.certificateCreated'),
    onSuccess: (c) => { refresh(); void downloadM365Certificate(c.id) },
  })
  const open = (c: M365Connection | 'new') => {
    setEditing(c)
    form.setFieldsValue(c === 'new'
      ? { name: '', directoryId: '', clientId: '', secret: '', secretExpiresAt: null }
      : { name: c.name, directoryId: c.directoryId, clientId: c.clientId, secret: '', secretExpiresAt: c.secretExpiresAt ? dayjs(c.secretExpiresAt) : null })
  }
  return (
    <Card size="small" title={t('siteAdmin.m365.connections')} extra={<Button icon={<PlusOutlined />} onClick={() => open('new')}>{t('siteAdmin.m365.addConnection')}</Button>}>
      <Table<M365Connection>
        rowKey="id"
        size="small"
        loading={connections.isLoading}
        dataSource={connections.data ?? []}
        pagination={false}
        locale={{ emptyText: t('siteAdmin.m365.noConnection') }}
        columns={[
          { title: t('siteAdmin.m365.name'), dataIndex: 'name' },
          { title: t('siteAdmin.m365.directoryId'), dataIndex: 'directoryId', render: (v: string) => <Typography.Text code>{v}</Typography.Text> },
          {
            title: t('siteAdmin.m365.credential'),
            render: (_, c) => c.hasCertificate
              ? (
                  <Space size={4} wrap>
                    <Tag color={c.certificateExpiresAt && dayjs(c.certificateExpiresAt).isBefore(dayjs().add(14, 'day')) ? 'orange' : 'green'}>
                      {t('siteAdmin.m365.certificateUntil', { date: dayjs(c.certificateExpiresAt).format('L') })}
                    </Tag>
                    <Typography.Text type="secondary" copyable={{ text: c.certificateThumbprint ?? '' }}>{c.certificateThumbprint?.slice(0, 8)}…</Typography.Text>
                  </Space>
                )
              : c.hasSecret
                ? <Tag color={c.secretExpiresAt && dayjs(c.secretExpiresAt).isBefore(dayjs().add(14, 'day')) ? 'orange' : 'green'}>
                    {c.secretExpiresAt ? t('siteAdmin.m365.secretUntil', { date: dayjs(c.secretExpiresAt).format('L') }) : t('siteAdmin.m365.secretSet')}
                  </Tag>
                : <Tag>{t('siteAdmin.m365.noSecret')}</Tag>,
          },
          {
            title: t('siteAdmin.m365.check'),
            render: (_, c) => !c.check ? '—' : (
              <Space size={4} wrap>
                <Tag color={c.check.signedIn ? 'green' : 'red'}>{c.check.signedIn ? t('siteAdmin.m365.signedIn') : t('siteAdmin.m365.signInFailed')}</Tag>
                {c.check.signedIn && <Tag color={c.check.canReadUsers ? 'green' : 'orange'}>{t(c.check.canReadUsers ? 'siteAdmin.m365.usersYes' : 'siteAdmin.m365.usersNo')}</Tag>}
                {c.check.signedIn && <Tag color={c.check.canListSites ? 'green' : 'default'}>{t(c.check.canListSites ? 'siteAdmin.m365.sitesYes' : 'siteAdmin.m365.sitesNo')}</Tag>}
                {(c.check.signInError || c.check.detail) && <Typography.Text type="secondary">{c.check.signInError ?? c.check.detail}</Typography.Text>}
              </Space>
            ),
          },
          {
            title: '',
            render: (_, c) => (
              <Space size={0} wrap>
                <Button type="link" loading={check.isPending && check.variables === c.id} disabled={!c.hasSecret && !c.hasCertificate} onClick={() => check.mutate(c.id)}>{t('siteAdmin.m365.checkNow')}</Button>
                <Button type="link" onClick={() => open(c)}>{t('siteAdmin.m365.edit')}</Button>
                {c.hasCertificate && <Button type="link" onClick={() => void downloadM365Certificate(c.id)}>{t('siteAdmin.m365.downloadCertificate')}</Button>}
                <Popconfirm title={t(c.hasCertificate ? 'siteAdmin.m365.renewCertificateConfirm' : 'siteAdmin.m365.createCertificateConfirm')} onConfirm={() => makeCertificate.mutate(c.id)}>
                  <Button type="link" loading={makeCertificate.isPending && makeCertificate.variables === c.id}>
                    {t(c.hasCertificate ? 'siteAdmin.m365.renewCertificate' : 'siteAdmin.m365.createCertificate')}
                  </Button>
                </Popconfirm>
                {(c.hasSecret || c.hasCertificate) && (
                  <Popconfirm title={t('siteAdmin.m365.removeSecretConfirm')} onConfirm={() => forget.mutate(c.id)}>
                    <Button type="link">{t('siteAdmin.m365.removeSecret')}</Button>
                  </Popconfirm>
                )}
                <Popconfirm title={t('siteAdmin.m365.deleteConnectionConfirm')} onConfirm={() => remove.mutate(c.id)}>
                  <Button type="link" danger>{t('siteAdmin.m365.delete')}</Button>
                </Popconfirm>
              </Space>
            ),
          },
        ]}
      />
      <Modal
        open={editing !== null}
        title={editing === 'new' ? t('siteAdmin.m365.addConnection') : t('siteAdmin.m365.editConnection')}
        onCancel={() => setEditing(null)}
        onOk={() => form.submit()}
        confirmLoading={save.isPending}
        okText={t('siteAdmin.save')}
        destroyOnHidden
      >
        <Typography.Paragraph type="secondary">{t('siteAdmin.m365.connectionHint')}</Typography.Paragraph>
        <Form form={form} layout="vertical" onFinish={(v) => save.mutate(v)}>
          <Form.Item name="name" label={t('siteAdmin.m365.name')} rules={[{ required: true, max: 200 }]}><Input /></Form.Item>
          <Form.Item name="directoryId" label={t('siteAdmin.m365.directoryId')} rules={[{ required: true }]}><Input placeholder="00000000-0000-0000-0000-000000000000" /></Form.Item>
          <Form.Item name="clientId" label={t('siteAdmin.m365.clientId')} rules={[{ required: true }]}><Input placeholder="00000000-0000-0000-0000-000000000000" /></Form.Item>
          <Form.Item name="secret" label={t('siteAdmin.m365.secretOptional')} extra={editing !== 'new' ? t('siteAdmin.m365.secretKeep') : t('siteAdmin.m365.secretOrCertificate')}>
            <Input.Password autoComplete="new-password" />
          </Form.Item>
          <Form.Item name="secretExpiresAt" label={t('siteAdmin.m365.secretExpires')}><DatePicker format="L" /></Form.Item>
        </Form>
      </Modal>
    </Card>
  )
}

function Totals({ run }: { run: M365RunResult }) {
  const { t } = useTranslation()
  const s = run.totals
  const items: [string, number | string][] = [
    ['files', s.files], ['folders', s.folders], ['bytes', formatBytes(s.bytes)], ['versions', s.versions], ['items', s.items], ['columns', s.columns],
    ['pages', s.pages], ['news', s.news], ['updated', s.updated], ['unchanged', s.unchanged], ['renamed', s.renamed], ['failed', s.failed],
    ['hashMismatches', s.hashMismatches], ['deletedAtSource', s.deletedAtSource], ['attachments', s.attachments],
  ]
  return (
    <Space size="large" wrap>
      {items.map(([k, v]) => <Statistic key={k} title={t(`siteAdmin.m365.stats.${k}`)} value={v} styles={k === 'failed' && s.failed > 0 ? { content: { color: 'var(--ant-color-error)' } } : undefined} />)}
    </Space>
  )
}

function RunDetails({ run }: { run: M365RunResult }) {
  const { t } = useTranslation()
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      <Typography.Text type="secondary">
        {t('siteAdmin.m365.ranAt', { start: dayjs(run.startedAt).format('L LT'), end: dayjs(run.finishedAt).format('LT'), throttled: run.throttled })}
      </Typography.Text>
      <Totals run={run} />
      {run.notes.length > 0 && <Alert type="info" showIcon title={t('siteAdmin.m365.notes')} description={<ul style={{ margin: 0 }}>{run.notes.map((n) => <li key={n}>{n}</li>)}</ul>} />}
      <Table
        rowKey={(r) => `${r.kind}:${r.name}`}
        size="small"
        pagination={false}
        dataSource={run.sources}
        columns={[
          { title: t('siteAdmin.m365.source'), dataIndex: 'name' },
          { title: t('siteAdmin.m365.target'), dataIndex: 'target' },
          {
            title: t('siteAdmin.m365.result'),
            render: (_, r) => t('siteAdmin.m365.sourceSummary', { files: r.stats.files, items: r.stats.items, pages: r.stats.pages + r.stats.news, failed: r.stats.failed }),
          },
        ]}
        expandable={{
          rowExpandable: (r) => r.problems.length > 0,
          expandedRowRender: (r) => <ul style={{ margin: 0 }}>{r.problems.map((p, i) => <li key={i}>{p}</li>)}</ul>,
        }}
      />
    </Space>
  )
}

/** The reconciliation report of a migration: inventory, dry run, last run, counts by kind and status, objects to look at. */
function Report({ id, onClose }: { id: string | null; onClose: () => void }) {
  const { t } = useTranslation()
  const report = useQuery({ queryKey: ['m365', 'report', id], queryFn: () => getM365Report(id!), enabled: !!id })
  const exporting = useApiMutation(() => exportM365Report(id!))
  const r = report.data
  const inventory = r?.migration.inventory
  return (
    <Drawer open={!!id} onClose={onClose} title={r ? t('siteAdmin.m365.reportOf', { name: r.migration.name }) : t('siteAdmin.m365.report')} size="min(960px, 100vw)" destroyOnHidden
      extra={<Button loading={exporting.isPending} onClick={() => exporting.mutate()}>{t('siteAdmin.export')}</Button>}>
      {r && (
        <Space orientation="vertical" size="large" style={{ width: '100%' }}>
          {inventory && (
            <Card size="small" title={t('siteAdmin.m365.inventory', { date: dayjs(inventory.scannedAt).format('L LT') })}>
              <Descriptions size="small" column={1} items={[
                ...inventory.sites.map((s) => ({
                  key: s.id,
                  label: s.name,
                  children: (
                    <Space orientation="vertical" size={0}>
                      <span>{t('siteAdmin.m365.siteSummary', {
                        libraries: s.drives.length, files: s.drives.reduce((a, d) => a + d.files, 0), bytes: formatBytes(s.drives.reduce((a, d) => a + d.bytes, 0)),
                        lists: s.lists.length, items: s.lists.reduce((a, l) => a + l.items, 0), pages: s.pages, news: s.news,
                      })}</span>
                      {s.errors.map((e) => <Typography.Text key={e} type="warning">{e}</Typography.Text>)}
                    </Space>
                  ),
                })),
                ...inventory.oneDrives.map((o) => ({
                  key: o.upn,
                  label: `OneDrive ${o.upn}`,
                  children: o.error ?? t('siteAdmin.m365.oneDriveSummary', { files: o.files, bytes: formatBytes(o.bytes), matched: o.targetUserId ? t('siteAdmin.m365.matched') : t('siteAdmin.m365.unmatched') }),
                })),
                {
                  key: 'people',
                  label: t('siteAdmin.m365.people'),
                  children: inventory.people.error ?? t('siteAdmin.m365.peopleSummary', { matched: inventory.people.matched, total: inventory.people.total }),
                },
              ]} />
            </Card>
          )}
          {r.dryRun && <Card size="small" title={t('siteAdmin.m365.dryRun')}><RunDetails run={r.dryRun} /></Card>}
          {r.lastRun && <Card size="small" title={t('siteAdmin.m365.lastRun')}><RunDetails run={r.lastRun} /></Card>}
          {r.counts.length > 0 && (
            <Card size="small" title={t('siteAdmin.m365.held')}>
              <Table rowKey={(c) => `${c.kind}:${c.status}`} size="small" pagination={false} dataSource={r.counts}
                columns={[
                  { title: t('siteAdmin.m365.kind'), dataIndex: 'kind', render: (k: string) => t(`siteAdmin.m365.kinds.${k}`, { defaultValue: k }) },
                  { title: t('siteAdmin.m365.status'), dataIndex: 'status', render: (s: string) => t(`siteAdmin.m365.itemStatuses.${s}`, { defaultValue: s }) },
                  { title: t('siteAdmin.m365.count'), dataIndex: 'count' },
                  { title: t('siteAdmin.m365.stats.bytes'), dataIndex: 'bytes', render: (b: number) => (b > 0 ? formatBytes(b) : '') },
                ]} />
            </Card>
          )}
          <Card size="small" title={t('siteAdmin.m365.issues', { count: r.issueTotal })}>
            <Table rowKey={(i) => `${i.kind}:${i.path}:${i.status}`} size="small" dataSource={r.issues} pagination={{ pageSize: 20, hideOnSinglePage: true }}
              locale={{ emptyText: t('siteAdmin.m365.noIssue') }}
              columns={[
                { title: t('siteAdmin.m365.kind'), dataIndex: 'kind', render: (k: string) => t(`siteAdmin.m365.kinds.${k}`, { defaultValue: k }) },
                { title: t('siteAdmin.m365.path'), dataIndex: 'path' },
                { title: t('siteAdmin.m365.status'), dataIndex: 'status', render: (s: string) => <Tag color={s === 'failed' || s === 'hash_mismatch' ? 'red' : 'default'}>{t(`siteAdmin.m365.itemStatuses.${s}`, { defaultValue: s })}</Tag> },
                { title: t('siteAdmin.m365.note'), dataIndex: 'note' },
              ]} />
          </Card>
        </Space>
      )}
    </Drawer>
  )
}

/** "Chuyển dữ liệu từ Microsoft 365" (docs/chuyen-tu-microsoft365.md): connections, migrations (scan, dry run, run, delta passes), report. */
export default function M365MigrationTab() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const connections = useQuery({ queryKey: ['m365', 'connections'], queryFn: listM365Connections })
  const migrations = useQuery({
    queryKey: ['m365', 'migrations'],
    queryFn: listM365Migrations,
    refetchInterval: (q) => ((q.state.data ?? []).some((m) => BUSY.includes(m.status)) ? 4000 : false),
  })
  const [creating, setCreating] = useState(false)
  const [reportId, setReportId] = useState<string | null>(null)
  const [form] = Form.useForm<MigrationValues>()
  const refresh = () => void qc.invalidateQueries({ queryKey: ['m365', 'migrations'] })
  const create = useApiMutation(
    (v: MigrationValues) => createM365Migration({ connectionId: v.connectionId, name: v.name, siteUrls: lines(v.siteUrls), oneDrives: lines(v.oneDrives),
      options: { versions: v.versions, permissions: v.permissions } }),
    { successMessage: t('siteAdmin.m365.created'), onSuccess: () => { setCreating(false); refresh() } },
  )
  const scan = useApiMutation((id: string) => scanM365Migration(id), { successMessage: t('siteAdmin.m365.queued'), onSuccess: refresh })
  const dry = useApiMutation((id: string) => dryRunM365Migration(id), { successMessage: t('siteAdmin.m365.queued'), onSuccess: refresh })
  const run = useApiMutation((id: string) => runM365Migration(id), { successMessage: t('siteAdmin.m365.queued'), onSuccess: refresh })
  const usable = (connections.data ?? []).filter((c) => c.hasSecret || c.hasCertificate)
  return (
    <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
      <Alert type="info" showIcon title={t('siteAdmin.m365.intro')} description={t('siteAdmin.m365.notMoved')} />
      <Connections />
      <Card size="small" title={t('siteAdmin.m365.migrations')}
        extra={<Button type="primary" icon={<PlusOutlined />} disabled={usable.length === 0} onClick={() => {
          form.setFieldsValue({ connectionId: usable[0]?.id, name: '', siteUrls: '', oneDrives: '', versions: 0, permissions: false })
          setCreating(true)
        }}>{t('siteAdmin.m365.newMigration')}</Button>}>
        <Table<M365Migration>
          rowKey="id"
          size="small"
          loading={migrations.isLoading}
          dataSource={migrations.data ?? []}
          locale={{ emptyText: t('siteAdmin.m365.noMigration') }}
          columns={[
            { title: t('siteAdmin.m365.name'), dataIndex: 'name' },
            {
              title: t('siteAdmin.m365.scope'),
              render: (_, m) => t('siteAdmin.m365.scopeSummary', { sites: m.scope.sites.length, oneDrives: m.scope.oneDrives.length }),
            },
            {
              title: t('siteAdmin.m365.status'),
              render: (_, m) => (
                <Space orientation="vertical" size={0}>
                  <Tag color={COLORS[m.status]}>{t(`siteAdmin.m365.statuses.${m.status}`)}</Tag>
                  {BUSY.includes(m.status) && <Progress percent={m.progress} size="small" style={{ width: 140 }} aria-label={t(`siteAdmin.m365.statuses.${m.status}`)} />}
                  {m.error && <Typography.Text type="danger">{m.error}</Typography.Text>}
                </Space>
              ),
            },
            { title: t('siteAdmin.m365.updated'), dataIndex: 'updatedAt', render: (v: string) => dayjs(v).format('L LT') },
            {
              title: '',
              render: (_, m) => {
                const busy = BUSY.includes(m.status)
                return (
                  <Space size={0} wrap>
                    <Button type="link" disabled={busy} onClick={() => scan.mutate(m.id)}>{t('siteAdmin.m365.scan')}</Button>
                    <Button type="link" disabled={busy} onClick={() => dry.mutate(m.id)}>{t('siteAdmin.m365.dryRunAction')}</Button>
                    <Popconfirm title={m.status === 'completed' ? t('siteAdmin.m365.deltaConfirm') : t('siteAdmin.m365.runConfirm')} onConfirm={() => run.mutate(m.id)} disabled={busy}>
                      <Button type="link" disabled={busy}>{m.status === 'completed' ? t('siteAdmin.m365.delta') : t('siteAdmin.m365.run')}</Button>
                    </Popconfirm>
                    <Button type="link" onClick={() => setReportId(m.id)}>{t('siteAdmin.m365.report')}</Button>
                  </Space>
                )
              },
            },
          ]}
        />
      </Card>
      <Modal open={creating} title={t('siteAdmin.m365.newMigration')} onCancel={() => setCreating(false)} onOk={() => form.submit()} confirmLoading={create.isPending}
        okText={t('siteAdmin.m365.create')} destroyOnHidden>
        <Form form={form} layout="vertical" onFinish={(v) => create.mutate(v)}>
          <Form.Item name="connectionId" label={t('siteAdmin.m365.connection')} rules={[{ required: true }]}>
            <Select options={usable.map((c) => ({ value: c.id, label: c.name }))} />
          </Form.Item>
          <Form.Item name="name" label={t('siteAdmin.m365.name')} rules={[{ required: true, max: 200 }]}><Input /></Form.Item>
          <Form.Item name="siteUrls" label={t('siteAdmin.m365.siteUrls')} extra={t('siteAdmin.m365.siteUrlsHint')}>
            <Input.TextArea rows={3} placeholder="https://contoso.sharepoint.com/sites/ke-toan" />
          </Form.Item>
          <Form.Item name="oneDrives" label={t('siteAdmin.m365.oneDrives')} extra={t('siteAdmin.m365.oneDrivesHint')}>
            <Input.TextArea rows={3} placeholder="lan.anh@contoso.com" />
          </Form.Item>
          <Form.Item name="versions" label={t('siteAdmin.m365.versions')} extra={t('siteAdmin.m365.versionsHint')}><InputNumber min={0} max={50} /></Form.Item>
          <Form.Item name="permissions" label={t('siteAdmin.m365.permissions')} extra={t('siteAdmin.m365.permissionsHint')} valuePropName="checked"><Switch /></Form.Item>
        </Form>
      </Modal>
      <Report id={reportId} onClose={() => setReportId(null)} />
    </Space>
  )
}

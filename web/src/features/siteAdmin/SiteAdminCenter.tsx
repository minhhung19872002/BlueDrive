import { useState } from 'react'
import { Alert, Button, Checkbox, Drawer, Flex, Form, Input, Modal, Popconfirm, Select, Space, Table, Tabs, Tag, Typography } from 'antd'
import { AddonInputNumber } from '@/components/WithAddon'
import { DownloadOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router-dom'
import dayjs from 'dayjs'
import {
  addOrgAssetLibrary,
  adminAccessReviews,
  adminSites,
  exportAdminSites,
  governanceReport,
  orgAssetLibraries,
  removeOrgAssetLibrary,
  setSiteOwners,
  setSiteQuota,
  setSiteDevices,
  setSiteRestriction,
  setSiteSharing,
  startAccessReviews,
  type AdminSiteRow,
  type AdminSiteStatus,
  type ExternalSharing,
  type GovernanceKind,
  type OrgAssetKind,
  type UnmanagedDeviceAccess,
} from '@/api/siteAdmin'
import { deleteSite, getSiteContents, listSites, purgeSite, restoreSite, setSiteLock, siteKeys, type SiteLockState } from '@/api/sites'
import PageHeader from '@/components/PageHeader'
import CustomWebPartsAdmin from './CustomWebPartsAdmin'
import M365MigrationTab from './M365MigrationTab'
import PrincipalSelect from '@/features/sharing/PrincipalSelect'
import { splitPrincipal, type PrincipalValue } from '@/features/sharing/levels'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatBytes } from '@/utils/format'

const SHARING: ExternalSharing[] = ['off', 'existing_guests', 'new_and_existing_guests', 'anyone']

/** Actions on one site: owners, quota, external sharing, lock, delete / restore, audit log. */
function SiteActions({ row, onClose }: { row: AdminSiteRow; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const refresh = () => void qc.invalidateQueries({ queryKey: ['admin-sites'] })
  const [primary, setPrimary] = useState<PrincipalValue | null>(null)
  const [others, setOthers] = useState<PrincipalValue[]>([])
  const [quota, setQuota] = useState<number>(Math.round((row.quotaBytes / 1024 ** 3) * 10) / 10)
  const [sharing, setSharing] = useState<ExternalSharing>(row.externalSharing)
  const [lock, setLock] = useState<SiteLockState>(row.lockState)
  const owners = useApiMutation(() => setSiteOwners(row.id, splitPrincipal(primary!.value).id, others.map((o) => splitPrincipal(o.value).id)), {
    successMessage: t('siteAdmin.saved'),
    onSuccess: refresh,
  })
  const saveQuota = useApiMutation(() => setSiteQuota(row.id, quota), { successMessage: t('siteAdmin.saved'), onSuccess: refresh })
  const saveSharing = useApiMutation(() => setSiteSharing(row.id, sharing), { successMessage: t('siteAdmin.saved'), onSuccess: refresh })
  const [groups, setGroups] = useState<PrincipalValue[]>((row.accessGroups ?? []).map((g) => ({ value: `group:${g.id}`, label: g.name || g.id })))
  const [undiscoverable, setUndiscoverable] = useState(row.restrictDiscovery)
  const saveRestriction = useApiMutation(() => setSiteRestriction(row.id, groups.map((g) => splitPrincipal(g.value).id), undiscoverable), {
    successMessage: t('siteAdmin.saved'),
    onSuccess: refresh,
    invalidate: [siteKeys.all],
  })
  const [devices, setDevices] = useState<UnmanagedDeviceAccess>(row.unmanagedDevices ?? 'full')
  const saveDevices = useApiMutation(() => setSiteDevices(row.id, devices), { successMessage: t('siteAdmin.saved'), onSuccess: refresh })
  const saveLock = useApiMutation(() => setSiteLock(row.id, lock), { successMessage: t('siteAdmin.saved'), onSuccess: refresh, invalidate: [siteKeys.all] })
  const remove = useApiMutation(() => deleteSite(row.id), { successMessage: t('siteAdmin.deleted'), onSuccess: () => { refresh(); onClose() } })
  const restore = useApiMutation(() => restoreSite(row.id), { successMessage: t('siteAdmin.restored'), onSuccess: () => { refresh(); onClose() } })
  const purge = useApiMutation(() => purgeSite(row.id), { successMessage: t('siteAdmin.purged'), onSuccess: () => { refresh(); onClose() } })
  return (
    <Drawer open onClose={onClose} size={560} title={row.title}>
      <Space orientation="vertical" style={{ width: '100%' }} size="large">
        <Space wrap>
          <Link to={`/sites/${row.alias}`}><Button>{t('siteAdmin.open')}</Button></Link>
          <Link to={`/admin/audit-logs?workspaceId=${row.spaceId}`}><Button>{t('siteAdmin.auditLog')}</Button></Link>
        </Space>
        {row.deletedAt ? (
          <Space wrap>
            <Button type="primary" loading={restore.isPending} onClick={() => restore.mutate()}>{t('siteAdmin.restore')}</Button>
            <Popconfirm title={t('siteAdmin.purgeConfirm')} okButtonProps={{ danger: true }} onConfirm={() => purge.mutate()}>
              <Button danger loading={purge.isPending}>{t('siteAdmin.purge')}</Button>
            </Popconfirm>
          </Space>
        ) : (
          <>
            <Form layout="vertical">
              <Form.Item label={t('siteAdmin.owners')} extra={row.owners.length ? row.owners.join(', ') : t('siteAdmin.noOwner', { name: row.suggestedOwner ?? '—' })}>
                <Space orientation="vertical" style={{ width: '100%' }}>
                  <PrincipalSelect types={['user']} value={primary} onChange={setPrimary} placeholder={t('siteAdmin.primaryOwner')} />
                  <PrincipalSelect multiple types={['user']} value={others} onChange={setOthers} placeholder={t('siteAdmin.otherOwners')} />
                  <Button disabled={!primary} loading={owners.isPending} onClick={() => owners.mutate()}>{t('siteAdmin.setOwners')}</Button>
                </Space>
              </Form.Item>
              <Form.Item label={t('siteAdmin.quota')} extra={t('siteAdmin.used', { used: formatBytes(row.usedBytes) })}>
                <Space>
                  <AddonInputNumber min={0.1} max={100000} step={1} value={quota} onChange={(v) => setQuota(v ?? quota)} addonAfter="GB" />
                  <Button loading={saveQuota.isPending} onClick={() => saveQuota.mutate()}>{t('siteAdmin.save')}</Button>
                </Space>
              </Form.Item>
              <Form.Item label={t('siteAdmin.sharing')} extra={t('siteAdmin.sharingHint')}>
                <Space>
                  <Select value={sharing} onChange={setSharing} style={{ width: 260 }} options={SHARING.map((s) => ({ value: s, label: t(`siteAdmin.sharingLevels.${s}`) }))} />
                  <Button loading={saveSharing.isPending} onClick={() => saveSharing.mutate()}>{t('siteAdmin.save')}</Button>
                </Space>
              </Form.Item>
              <Form.Item label={t('siteAdmin.devices')} extra={t('siteAdmin.devicesHint')} htmlFor="site-devices">
                <Flex gap={8}>
                  <Select id="site-devices" value={devices} onChange={setDevices} style={{ flex: 1, minWidth: 0 }}
                    options={(['full', 'web_only', 'blocked'] as UnmanagedDeviceAccess[]).map((d) => ({ value: d, label: t(`settings.unmanagedDevices.${d}`) }))} />
                  <Button loading={saveDevices.isPending} onClick={() => saveDevices.mutate()}>{t('siteAdmin.save')}</Button>
                </Flex>
              </Form.Item>
              <Form.Item label={t('siteAdmin.lock')}>
                <Space>
                  <Select value={lock} onChange={setLock} style={{ width: 200 }}
                    options={(['none', 'read_only', 'no_access'] as SiteLockState[]).map((l) => ({ value: l, label: t(`siteAdmin.locks.${l}`) }))} />
                  <Button loading={saveLock.isPending} onClick={() => saveLock.mutate()}>{t('siteAdmin.save')}</Button>
                </Space>
              </Form.Item>
              <Form.Item label={t('siteAdmin.restriction')} extra={t('siteAdmin.restrictionHint')}>
                <Space orientation="vertical" style={{ width: '100%' }}>
                  {!row.isHomeSite && <PrincipalSelect multiple types={['group']} value={groups} onChange={setGroups} placeholder={t('siteAdmin.accessGroups')} />}
                  <Checkbox checked={undiscoverable} onChange={(e) => setUndiscoverable(e.target.checked)}>{t('siteAdmin.restrictDiscovery')}</Checkbox>
                  <Button disabled={groups.length > 10} loading={saveRestriction.isPending} onClick={() => saveRestriction.mutate()}>{t('siteAdmin.saveRestriction')}</Button>
                </Space>
              </Form.Item>
            </Form>
            {!row.isHomeSite && (
              <Popconfirm title={t('siteAdmin.deleteConfirm')} onConfirm={() => remove.mutate()}>
                <Button danger>{t('siteAdmin.delete')}</Button>
              </Popconfirm>
            )}
          </>
        )}
      </Space>
    </Drawer>
  )
}

function ActiveSites() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const [query, setQuery] = useState('')
  const status = (params.get('status') as AdminSiteStatus | null) ?? 'active'
  const [sort, setSort] = useState<'title' | 'storage' | 'activity' | 'created'>('title')
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState<string[]>([])
  const [open, setOpen] = useState<AdminSiteRow | null>(null)
  const [reviewDays, setReviewDays] = useState(14)
  const filter = { query: query || undefined, status, sort, page, pageSize: 50 }
  const data = useQuery({ queryKey: ['admin-sites', filter], queryFn: () => adminSites(filter) })
  const review = useApiMutation(() => startAccessReviews(selected, reviewDays), {
    successMessage: (r) => t('siteAdmin.reviewsStarted', { count: r.started }),
    onSuccess: () => setSelected([]),
  })
  return (
    <>
      <Space wrap style={{ marginBottom: 12 }}>
        <Input.Search allowClear placeholder={t('siteAdmin.search')} onSearch={(v) => { setQuery(v); setPage(1) }} style={{ width: 280 }} />
        <Select value={status} style={{ width: 200 }} aria-label={t('siteAdmin.state')} onChange={(v) => { setParams({ status: v }); setPage(1) }}
          options={(['active', 'locked', 'restricted', 'ownerless', 'inactive', 'deleted', 'all'] as AdminSiteStatus[]).map((s) => ({ value: s, label: t(`siteAdmin.statuses.${s}`) }))} />
        <Select value={sort} style={{ width: 200 }} aria-label={t('siteSearch.sort.label')} onChange={setSort}
          options={(['title', 'storage', 'activity', 'created'] as const).map((s) => ({ value: s, label: t(`siteAdmin.sorts.${s}`) }))} />
        <Button icon={<DownloadOutlined />} onClick={() => void exportAdminSites(filter, 'xlsx')}>{t('siteAdmin.export')}</Button>
        {selected.length > 0 && (
          <Space>
            <AddonInputNumber min={1} max={90} value={reviewDays} onChange={(v) => setReviewDays(v ?? 14)} addonAfter={t('siteAdmin.days')} />
            <Button type="primary" loading={review.isPending} onClick={() => review.mutate()}>{t('siteAdmin.startReview', { count: selected.length })}</Button>
          </Space>
        )}
      </Space>
      <div className="bs-table-scroll">
      <Table
        rowKey="id"
        size="small"
        loading={data.isLoading}
        dataSource={data.data?.items ?? []}
        rowSelection={{
          selectedRowKeys: selected,
          onChange: (k) => setSelected(k as string[]),
          getCheckboxProps: (r) => ({ 'aria-label': t('siteAdmin.selectSite', { name: r.title }) }) as Record<string, string>,
          columnTitle: (
            <Checkbox
              aria-label={t('siteAdmin.selectAll')}
              checked={(data.data?.items.length ?? 0) > 0 && (data.data?.items ?? []).every((r) => selected.includes(r.id))}
              onChange={(e) => setSelected(e.target.checked ? (data.data?.items ?? []).map((r) => r.id) : [])}
            />
          ),
        }}
        pagination={{ current: page, pageSize: 50, total: data.data?.total ?? 0, onChange: setPage, showSizeChanger: false }}
        columns={[
          { title: t('siteAdmin.site'), render: (_, r) => <Button type="link" style={{ padding: 0 }} onClick={() => setOpen(r)}>{r.title}</Button> },
          { title: t('siteAdmin.type'), render: (_, r) => <>{t(`sites.types.${r.type}`)}{r.isHub && <Tag color="blue" style={{ marginLeft: 4 }}>hub</Tag>}{r.isHomeSite && <Tag color="gold">{t('siteAdmin.home')}</Tag>}</> },
          { title: t('siteAdmin.hub'), dataIndex: 'hubTitle' },
          { title: t('siteAdmin.owners'), render: (_, r) => (r.owners.length ? r.owners.join(', ') : <Tag color="red">{t('siteAdmin.statuses.ownerless')}</Tag>) },
          { title: t('siteAdmin.storage'), render: (_, r) => `${formatBytes(r.usedBytes)} / ${formatBytes(r.quotaBytes)}` },
          { title: t('siteAdmin.lastActivity'), render: (_, r) => dayjs(r.lastActivityAt).format('L') },
          { title: t('siteAdmin.label'), dataIndex: 'labelName' },
          { title: t('siteAdmin.sharing'), render: (_, r) => t(`siteAdmin.sharingLevels.${r.externalSharing}`) },
          { title: t('siteAdmin.state'), render: (_, r) => (r.deletedAt ? <Tag>{t('siteAdmin.statuses.deleted')}</Tag> : r.lockState !== 'none' ? <Tag color="orange">{t(`siteAdmin.locks.${r.lockState}`)}</Tag> : null) },
        ]}
      />
      </div>
      {open && <SiteActions row={open} onClose={() => setOpen(null)} />}
    </>
  )
}

function Reports() {
  const { t } = useTranslation()
  const [kind, setKind] = useState<GovernanceKind>('external')
  const data = useQuery({ queryKey: ['governance', kind], queryFn: () => governanceReport(kind) })
  return (
    <>
      <Select value={kind} onChange={setKind} style={{ width: 320, marginBottom: 12 }}
        options={(['external', 'anyone_links', 'unique_permissions', 'labels'] as GovernanceKind[]).map((k) => ({ value: k, label: t(`siteAdmin.reports.${k}`) }))} />
      <Typography.Paragraph type="secondary">{t(`siteAdmin.reportHints.${kind}`)}</Typography.Paragraph>
      <Table
        rowKey={(r) => `${r.siteId}:${r.itemId ?? ''}`}
        size="small"
        loading={data.isLoading}
        dataSource={data.data ?? []}
        pagination={{ pageSize: 50 }}
        columns={[
          { title: t('siteAdmin.site'), render: (_, r) => <Link to={`/sites/${r.siteAlias}`}>{r.siteTitle}</Link> },
          ...(kind === 'anyone_links' || kind === 'labels' ? [{ title: t(kind === 'labels' ? 'siteAdmin.label' : 'siteAdmin.item'), dataIndex: 'itemName' }] : []),
          ...(kind === 'anyone_links'
            ? [
                { title: t('siteAdmin.linkRight'), render: (_: unknown, r: { detail?: string | null }) => t(`siteAdmin.linkRights.${r.detail ?? 'view'}`) },
                { title: t('siteAdmin.expires'), render: (_: unknown, r: { date?: string | null }) => (r.date ? dayjs(r.date).format('L') : <Tag color="red">{t('siteAdmin.never')}</Tag>) },
              ]
            : []),
          { title: t(kind === 'anyone_links' ? 'siteAdmin.opened' : 'siteAdmin.count'), dataIndex: 'count' },
        ]}
      />
    </>
  )
}

function Reviews() {
  const { t } = useTranslation()
  const data = useQuery({ queryKey: ['admin-access-reviews'], queryFn: adminAccessReviews })
  return (
    <>
      <Typography.Paragraph type="secondary">{t('siteAdmin.reviewsHint')}</Typography.Paragraph>
      <Table
        rowKey="id"
        size="small"
        loading={data.isLoading}
        dataSource={data.data ?? []}
        columns={[
          { title: t('siteAdmin.site'), render: (_, r) => <Link to={`/sites/${r.siteAlias}/settings`}>{r.siteTitle}</Link> },
          { title: t('siteAdmin.reviewStatus'), render: (_, r) => <Tag color={r.status === 'confirmed' ? 'green' : r.status === 'expired' ? 'red' : 'blue'}>{t(`siteAdmin.reviewStatuses.${r.status}`)}</Tag> },
          { title: t('siteAdmin.started'), render: (_, r) => dayjs(r.createdAt).format('L') },
          { title: t('siteAdmin.due'), render: (_, r) => dayjs(r.dueAt).format('L') },
          { title: t('siteAdmin.confirmedBy'), render: (_, r) => (r.decidedBy ? `${r.decidedBy} · ${dayjs(r.decidedAt).format('L')}` : '') },
          { title: t('siteAdmin.note'), dataIndex: 'note' },
        ]}
      />
    </>
  )
}

function AssetLibraries() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const data = useQuery({ queryKey: ['org-asset-libraries'], queryFn: orgAssetLibraries })
  const [adding, setAdding] = useState(false)
  const [siteId, setSiteId] = useState<string>()
  const [libraryId, setLibraryId] = useState<string>()
  const [kind, setKind] = useState<OrgAssetKind>('images')
  const [name, setName] = useState('')
  const sites = useQuery({ queryKey: ['admin-asset-sites'], queryFn: () => listSites('all'), enabled: adding })
  const contents = useQuery({ queryKey: ['site-contents', siteId], queryFn: () => getSiteContents(siteId!), enabled: !!siteId })
  const add = useApiMutation(() => addOrgAssetLibrary({ siteId: siteId!, libraryId: libraryId!, kind, name }), {
    successMessage: t('siteAdmin.saved'),
    onSuccess: () => {
      setAdding(false)
      void qc.invalidateQueries({ queryKey: ['org-asset-libraries'] })
    },
  })
  const remove = useApiMutation((id: string) => removeOrgAssetLibrary(id), {
    successMessage: t('siteAdmin.deleted'),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['org-asset-libraries'] }),
  })
  return (
    <>
      <Space style={{ marginBottom: 12 }}>
        <Button type="primary" onClick={() => setAdding(true)}>{t('siteAdmin.addAssetLibrary')}</Button>
        <Typography.Text type="secondary">{t('siteAdmin.assetsHint')}</Typography.Text>
      </Space>
      <Table
        rowKey="id"
        size="small"
        loading={data.isLoading}
        dataSource={data.data ?? []}
        pagination={false}
        columns={[
          { title: t('siteAdmin.assetName'), dataIndex: 'name' },
          { title: t('siteAdmin.assetKind'), render: (_, r) => t(`siteAdmin.assetKinds.${r.kind}`) },
          { title: t('siteAdmin.site'), render: (_, r) => <Link to={`/sites/${r.siteAlias}`}>{r.siteTitle}</Link> },
          { title: t('siteAdmin.library'), dataIndex: 'libraryName' },
          {
            title: '',
            width: 80,
            render: (_, r) => (
              <Popconfirm title={t('siteAdmin.removeConfirm')} onConfirm={() => remove.mutate(r.id)}>
                <Button danger type="text">{t('siteAdmin.remove')}</Button>
              </Popconfirm>
            ),
          },
        ]}
      />
      <Modal open={adding} title={t('siteAdmin.addAssetLibrary')} onCancel={() => setAdding(false)} onOk={() => add.mutate()}
        okButtonProps={{ disabled: !siteId || !libraryId, loading: add.isPending }}>
        <Form layout="vertical">
          <Form.Item label={t('siteAdmin.site')} required>
            <Select showSearch optionFilterProp="label" value={siteId} onChange={(v) => { setSiteId(v); setLibraryId(undefined) }}
              options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.title }))} />
          </Form.Item>
          <Form.Item label={t('siteAdmin.library')} required>
            <Select value={libraryId} onChange={setLibraryId} options={(contents.data?.libraries ?? []).map((l) => ({ value: l.id, label: l.name }))} />
          </Form.Item>
          <Form.Item label={t('siteAdmin.assetKind')}>
            <Select value={kind} onChange={setKind} options={(['images', 'templates', 'fonts'] as OrgAssetKind[]).map((k) => ({ value: k, label: t(`siteAdmin.assetKinds.${k}`) }))} />
          </Form.Item>
          <Form.Item label={t('siteAdmin.assetName')}>
            <Input value={name} onChange={(e) => setName(e.target.value)} maxLength={255} />
          </Form.Item>
        </Form>
      </Modal>
    </>
  )
}

/** BlueSite admin center (spec 7, SharePoint admin center): active sites, governance reports, access reviews, organisation assets. */
export default function SiteAdminCenter() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const tab = params.get('tab') ?? 'sites'
  return (
    <>
      <PageHeader title={t('siteAdmin.title')} description={t('siteAdmin.description')} />
      <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('siteAdmin.policiesHint')} action={<Link to="/admin/settings"><Button size="small">{t('siteAdmin.policies')}</Button></Link>} />
      <Tabs
        activeKey={tab}
        onChange={(v) => setParams({ tab: v })}
        items={[
          { key: 'sites', label: t('siteAdmin.tabs.sites'), children: <ActiveSites /> },
          { key: 'reports', label: t('siteAdmin.tabs.reports'), children: <Reports /> },
          { key: 'reviews', label: t('siteAdmin.tabs.reviews'), children: <Reviews /> },
          { key: 'assets', label: t('siteAdmin.tabs.assets'), children: <AssetLibraries /> },
          { key: 'webparts', label: t('siteAdmin.tabs.webparts'), children: <CustomWebPartsAdmin /> },
          { key: 'm365', label: t('siteAdmin.tabs.m365'), children: <M365MigrationTab /> },
        ]}
      />
    </>
  )
}

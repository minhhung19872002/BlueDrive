import { useState } from 'react'
import { Alert, App, Button, Card, Input, Select, Space, Switch, Tag, Typography } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import {
  acceptHubVisitors,
  associateHub,
  cancelHubRequest,
  decideHubJoin,
  hubJoinRequests,
  hubPermissions,
  hubVisitors,
  listHubs,
  registerHub,
  setHomeSite,
  setHubApproval,
  setHubPermissions,
  setHubVisitors,
  siteHubRequests,
  type HubJoinRequest,
  type Site,
} from '@/api/sites'
import SimpleList from '@/components/SimpleList'
import PrincipalSelect from '@/features/sharing/PrincipalSelect'
import { splitPrincipal, type PrincipalValue } from '@/features/sharing/levels'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatDateTime } from '@/utils/format'
import NavigationEditor from './NavigationEditor'

function HubPermissions({ site }: { site: Site }) {
  const { t } = useTranslation()
  const loaded = useQuery({ queryKey: ['hubs', site.id, 'permissions'], queryFn: () => hubPermissions(site.id) })
  const [value, setValue] = useState<PrincipalValue[]>([])
  // Principal ids are the ids of users, groups, units and roles.
  const save = useApiMutation((ids: string[]) => setHubPermissions(site.id, ids), {
    successMessage: t('hubs.saved'),
    onSuccess: () => {
      setValue([])
      void loaded.refetch()
    },
  })
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      <Typography.Text type="secondary">{t('hubs.permissionsHint')}</Typography.Text>
      <Typography.Text>{t('hubs.allowedCount', { count: loaded.data?.length ?? 0 })}</Typography.Text>
      <PrincipalSelect multiple types={['user', 'group', 'organization']} value={value} onChange={setValue} />
      <Space>
        <Button type="primary" disabled={value.length === 0} loading={save.isPending} onClick={() => save.mutate(value.map((v) => splitPrincipal(v.value).id))}>{t('hubs.replaceAllowed')}</Button>
        <Button disabled={(loaded.data?.length ?? 0) === 0} onClick={() => save.mutate([])}>{t('hubs.allowEveryone')}</Button>
      </Space>
    </Space>
  )
}

/** SP-047: whether joining waits for the hub's owners, and the sites waiting. */
function HubApproval({ site, on, onChanged }: { site: Site; on: boolean; onChanged: () => void }) {
  const { t } = useTranslation()
  const { modal } = App.useApp()
  const requests = useQuery({ queryKey: ['hubs', site.id, 'join-requests'], queryFn: () => hubJoinRequests(site.id) })
  const toggle = useApiMutation((v: boolean) => setHubApproval(site.id, v), { successMessage: t('hubs.saved'), onSuccess: onChanged })
  const decide = useApiMutation((v: { id: string; approve: boolean; note?: string }) => decideHubJoin(site.id, v.id, v.approve, v.note), {
    successMessage: (_, v) => t(v.approve ? 'hubs.joinApproved' : 'hubs.joinDeclined'),
    onSuccess: () => {
      void requests.refetch()
      onChanged()
    },
  })
  const decline = (r: HubJoinRequest) => {
    let note = ''
    modal.confirm({
      title: t('hubs.declineTitle', { site: r.siteTitle }),
      content: <Input.TextArea rows={3} maxLength={2000} placeholder={t('hubs.declineNote')} aria-label={t('hubs.declineNote')} onChange={(e) => { note = e.target.value }} />,
      okText: t('hubs.decline'),
      okButtonProps: { danger: true },
      onOk: () => decide.mutateAsync({ id: r.id, approve: false, note: note.trim() || undefined }),
    })
  }
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      <Space><Switch checked={on} loading={toggle.isPending} onChange={(v) => toggle.mutate(v)} aria-label={t('hubs.requireApproval')} />{t('hubs.requireApproval')}</Space>
      <Typography.Text type="secondary">{t('hubs.requireApprovalHint')}</Typography.Text>
      {(on || (requests.data ?? []).length > 0) && (
        <SimpleList size="small" loading={requests.isLoading} dataSource={requests.data ?? []} locale={{ emptyText: t('hubs.noJoinRequests') }} renderItem={(r) => (
          <SimpleList.Item
            actions={[
              <Button key="yes" size="small" type="primary" loading={decide.isPending && decide.variables?.id === r.id} onClick={() => decide.mutate({ id: r.id, approve: true })}>{t('hubs.approve')}</Button>,
              <Button key="no" size="small" onClick={() => decline(r)}>{t('hubs.decline')}</Button>,
            ]}
          >
            <SimpleList.Item.Meta title={<Link to={`/sites/${r.siteAlias}`}>{r.siteTitle}</Link>} description={`${r.requesterName} · ${formatDateTime(r.createdAt)}`} />
          </SimpleList.Item>
        )} />
      )}
    </Space>
  )
}

/** SP-049: on a hub, who its visitors are; on a joined site, whether they may read it. */
function HubVisitors({ site }: { site: Site }) {
  const { t } = useTranslation()
  const loaded = useQuery({ queryKey: ['hubs', site.id, 'visitors', site.hubId ?? null], queryFn: () => hubVisitors(site.id) })
  const [adding, setAdding] = useState<PrincipalValue[]>([])
  const done = () => {
    setAdding([])
    void loaded.refetch()
  }
  const save = useApiMutation((v: { on: boolean; ids: string[] }) => setHubVisitors(site.id, v.on, v.ids), { successMessage: t('hubs.saved'), onSuccess: done })
  const accept = useApiMutation((on: boolean) => acceptHubVisitors(site.id, on), { successMessage: t('hubs.saved'), onSuccess: done })
  const data = loaded.data
  // A joined site has nothing to decide until its hub shares its visitors.
  if (!data || (!site.isHub && !data.on)) return null
  const ids = data.visitors.map((v) => v.id)
  const label = t(site.isHub ? 'hubs.syncVisitors' : 'hubs.acceptVisitors')
  return (
    <Card size="small" title={t('hubs.visitors')}>
      <Space orientation="vertical" style={{ width: '100%' }}>
        <Space>
          <Switch checked={site.isHub ? data.on : data.accepted} loading={save.isPending || accept.isPending} aria-label={label}
            onChange={(on) => (site.isHub ? save.mutate({ on, ids }) : accept.mutate(on))} />
          {label}
        </Space>
        <Typography.Text type="secondary">{t(site.isHub ? 'hubs.syncVisitorsHint' : 'hubs.acceptVisitorsHint')}</Typography.Text>
        <Space wrap>
          {data.visitors.length === 0 && <Typography.Text>{t('hubs.noVisitors')}</Typography.Text>}
          {data.visitors.map((v) => (
            <Tag key={v.id} style={{ maxWidth: 280, overflow: 'hidden', textOverflow: 'ellipsis' }} closable={site.isHub && !save.isPending && { 'aria-label': t('hubs.removeVisitor', { name: v.name }) }}
              onClose={(e) => {
                e.preventDefault() // the list is what the server says
                save.mutate({ on: data.on, ids: ids.filter((id) => id !== v.id) })
              }}
            >
              {v.name}
            </Tag>
          ))}
        </Space>
        {site.isHub && (
          <>
            <PrincipalSelect multiple types={['user', 'group', 'organization']} value={adding} onChange={setAdding} />
            <Button type="primary" disabled={adding.length === 0} loading={save.isPending} onClick={() => save.mutate({ on: data.on, ids: [...new Set([...ids, ...adding.map((a) => splitPrincipal(a.value).id)])] })}>
              {t('hubs.addVisitors')}
            </Button>
          </>
        )}
      </Space>
    </Card>
  )
}

/** Hub settings of a site (spec 6.7.1–6.7.2): register as hub, join a hub, hub navigation and permissions, home site. */
export default function SiteHubTab({ site }: { site: Site }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const hubs = useQuery({ queryKey: ['hubs'], queryFn: listHubs })
  const refresh = () => {
    void qc.invalidateQueries({ queryKey: ['sites'] })
    void qc.invalidateQueries({ queryKey: ['hubs'] })
  }
  const register = useApiMutation((on: boolean) => registerHub(site.id, on), { successMessage: t('hubs.saved'), onSuccess: refresh })
  const waiting = useQuery({ queryKey: ['hubs', site.id, 'my-request'], queryFn: () => siteHubRequests(site.id), enabled: site.rights.manage || site.rights.administer })
  const asked = waiting.data?.[0]
  const associate = useApiMutation((hubId: string | null) => associateHub(site.id, hubId), {
    successMessage: (pending) => t(pending ? 'hubs.joinAsked' : 'hubs.saved'),
    onSuccess: refresh,
  })
  const cancelAsk = useApiMutation(() => cancelHubRequest(site.id), { successMessage: t('hubs.joinCancelled'), onSuccess: refresh })
  const home = useApiMutation((on: boolean) => setHomeSite(site.id, on), { successMessage: t('hubs.saved'), onSuccess: () => { refresh(); void qc.invalidateQueries({ queryKey: ['global-navigation'] }) } })
  const options = (hubs.data ?? []).filter((h) => h.id !== site.id && (h.canAssociate || h.id === site.hubId)).map((h) => ({ value: h.id, label: h.requiresApproval && h.id !== site.hubId ? t('hubs.withApproval', { hub: h.title }) : h.title }))
  return (
    <Space orientation="vertical" size={16} style={{ width: '100%', maxWidth: 900 }}>
      {site.rights.administer && (
        <Card size="small" title={t('hubs.registration')}>
          <Space orientation="vertical">
            <Space><Switch checked={site.isHub} loading={register.isPending} onChange={(on) => register.mutate(on)} aria-label={t('hubs.isHub')} />{t('hubs.isHub')}</Space>
            <Typography.Text type="secondary">{t('hubs.registrationHint')}</Typography.Text>
          </Space>
        </Card>
      )}
      {site.rights.manage && (
        <Card size="small" title={site.isHub ? t('hubs.parent') : t('hubs.association')}>
          <Select allowClear style={{ width: 360, maxWidth: '100%' }} value={site.hubId ?? undefined} loading={hubs.isLoading || associate.isPending} placeholder={t('hubs.none')}
            onChange={(v) => associate.mutate(v ?? null)} options={options} aria-label={t('hubs.association')} />
          {asked && (
            <Alert style={{ marginTop: 8 }} type="warning" showIcon title={t('hubs.joinWaiting', { hub: asked.hubTitle, date: formatDateTime(asked.createdAt) })}
              action={<Button size="small" loading={cancelAsk.isPending} onClick={() => cancelAsk.mutate(undefined)}>{t('hubs.joinCancel')}</Button>} />
          )}
          {site.hubId && <Alert style={{ marginTop: 8 }} type="info" showIcon title={t('hubs.themeNote')} />}
        </Card>
      )}
      {site.isHub && (site.rights.design || site.rights.administer) && (
        <Card size="small" title={t('hubs.navigation')}>
          <NavigationEditor site={site} area="hub" />
        </Card>
      )}
      {site.isHub && (site.rights.manage || site.rights.administer) && (
        <Card size="small" title={t('hubs.permissions')}><HubPermissions site={site} /></Card>
      )}
      {site.isHub && (site.rights.manage || site.rights.administer) && (
        <Card size="small" title={t('hubs.joinRequests')}>
          <HubApproval site={site} on={hubs.data?.find((h) => h.id === site.id)?.requiresApproval ?? false} onChanged={refresh} />
        </Card>
      )}
      {(site.isHub || site.hubId) && (site.rights.manage || site.rights.administer) && <HubVisitors site={site} />}
      {site.rights.administer && site.type === 'communication' && (
        <Card size="small" title={t('hubs.homeSite')}>
          <Space orientation="vertical">
            <Space><Switch checked={site.isHomeSite} loading={home.isPending} onChange={(on) => home.mutate(on)} aria-label={t('hubs.homeSite')} />{t('hubs.homeSite')}</Space>
            <Typography.Text type="secondary">{t('hubs.homeSiteHint')}</Typography.Text>
          </Space>
        </Card>
      )}
    </Space>
  )
}

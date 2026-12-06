import { useState } from 'react'
import { Alert, Button, Card, Select, Space, Switch, Typography } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { associateHub, hubPermissions, listHubs, registerHub, setHomeSite, setHubPermissions, type Site } from '@/api/sites'
import PrincipalSelect from '@/features/sharing/PrincipalSelect'
import { splitPrincipal, type PrincipalValue } from '@/features/sharing/levels'
import { useApiMutation } from '@/hooks/useApiMutation'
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
  const associate = useApiMutation((hubId: string | null) => associateHub(site.id, hubId), { successMessage: t('hubs.saved'), onSuccess: refresh })
  const home = useApiMutation((on: boolean) => setHomeSite(site.id, on), { successMessage: t('hubs.saved'), onSuccess: () => { refresh(); void qc.invalidateQueries({ queryKey: ['global-navigation'] }) } })
  const options = (hubs.data ?? []).filter((h) => h.id !== site.id && (h.canAssociate || h.id === site.hubId)).map((h) => ({ value: h.id, label: h.title }))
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
          <Select allowClear style={{ width: 360 }} value={site.hubId ?? undefined} loading={hubs.isLoading || associate.isPending} placeholder={t('hubs.none')}
            onChange={(v) => associate.mutate(v ?? null)} options={options} aria-label={t('hubs.association')} />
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

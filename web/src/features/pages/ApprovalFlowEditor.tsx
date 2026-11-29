import { useState } from 'react'
import { Alert, Button, Card, Select, Space, Switch, Typography } from 'antd'
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getApprovalFlow, pageKeys, saveApprovalFlow, type ApprovalFlow } from '@/api/pages'
import type { Site } from '@/api/sites'
import { lookupUsers } from '@/api/users'
import { useApiMutation } from '@/hooks/useApiMutation'

function Approvers({ value, onChange }: { value: string[]; onChange: (v: string[]) => void }) {
  const { t } = useTranslation()
  const [options, setOptions] = useState<{ value: string; label: string }[]>([])
  return (
    <Select
      mode="multiple"
      value={value}
      onChange={onChange}
      style={{ width: '100%' }}
      filterOption={false}
      placeholder={t('pages.flow.anyApprover')}
      onSearch={(q) => void lookupUsers(q).then((r) => setOptions(r.map((u) => ({ value: u.id, label: u.fullName }))))}
      options={options}
      aria-label={t('pages.flow.approvers')}
    />
  )
}

function Editor({ site, initial }: { site: Site; initial: ApprovalFlow }) {
  const { t } = useTranslation()
  const [flow, setFlow] = useState<ApprovalFlow>(initial)
  const save = useApiMutation(() => saveApprovalFlow(site.id, flow), { successMessage: t('sites.settings.saved'), invalidate: [pageKeys.flow(site.id)] })
  return (
    <Space direction="vertical" style={{ width: '100%', maxWidth: 720 }} size={12}>
      <Alert type="info" showIcon message={t('pages.flow.hint')} />
      <Space>
        <Switch checked={flow.enabled} onChange={(v) => setFlow({ ...flow, enabled: v })} disabled={!site.rights.manage} aria-label={t('pages.flow.enabled')} />
        <Typography.Text>{t('pages.flow.enabled')}</Typography.Text>
      </Space>
      {flow.enabled &&
        flow.steps.map((s, i) => (
          <Card
            key={i}
            size="small"
            title={t('pages.flow.step', { n: i + 1 })}
            extra={<Button size="small" type="text" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} onClick={() => setFlow({ ...flow, steps: flow.steps.filter((_, j) => j !== i) })} />}
          >
            <Approvers value={s.approverIds} onChange={(v) => setFlow({ ...flow, steps: flow.steps.map((x, j) => (j === i ? { approverIds: v } : x)) })} />
          </Card>
        ))}
      {flow.enabled && flow.steps.length < 10 && (
        <Button icon={<PlusOutlined />} onClick={() => setFlow({ ...flow, steps: [...flow.steps, { approverIds: [] }] })}>
          {t('pages.flow.addStep')}
        </Button>
      )}
      <Button type="primary" onClick={() => save.mutate()} loading={save.isPending} disabled={!site.rights.manage}>
        {t('common.save')}
      </Button>
    </Space>
  )
}

/** The site's page approval flow (S-205): steps with named approvers (empty = anyone who may approve pages). */
export default function ApprovalFlowEditor({ site }: { site: Site }) {
  const flow = useQuery({ queryKey: pageKeys.flow(site.id), queryFn: () => getApprovalFlow(site.id) })
  if (!flow.data) return null
  return <Editor key={flow.dataUpdatedAt} site={site} initial={{ enabled: flow.data.enabled, steps: flow.data.steps ?? [] }} />
}

import { useMemo, useState } from 'react'
import { Alert, Card, Col, Form, Input, Modal, Radio, Result, Row, Select, Space, Steps, Typography } from 'antd'
import { AddonInput } from '@/components/WithAddon'
import { GlobalOutlined, NotificationOutlined, TeamOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { listLabels } from '@/api/labels'
import { checkAlias, createSite, listSiteTemplates, siteKeys, type CreateSiteRequest, type SiteType } from '@/api/sites'
import { useApiMutation } from '@/hooks/useApiMutation'
import { useDebouncedValue } from '@/hooks/useDebouncedValue'
import { useEntitlements } from './hooks'
import { suggestAlias } from './siteLinks'

const LANGUAGE_OPTIONS = ['en', 'vi', 'fr', 'de', 'es', 'it', 'pt', 'ja', 'ko', 'zh', 'th', 'id', 'ms', 'ar', 'he', 'ru']

function timeZones(): string[] {
  const intl = Intl as unknown as { supportedValuesOf?: (k: string) => string[] }
  return intl.supportedValuesOf?.('timeZone') ?? ['UTC', 'Asia/Ho_Chi_Minh', 'Asia/Singapore', 'Europe/London', 'America/New_York']
}

interface Props {
  open: boolean
  onClose: () => void
}

/** "Tạo site" (S-106, S-107): type → template → name, address checked while typed, privacy, language, time zone. */
export default function CreateSiteModal({ open, onClose }: Props) {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const entitlements = useEntitlements()
  const [step, setStep] = useState(0)
  const [type, setType] = useState<SiteType>('team')
  const [template, setTemplate] = useState<string | undefined>()
  const [aliasTouched, setAliasTouched] = useState(false)
  const [requested, setRequested] = useState(false)
  const [form] = Form.useForm<CreateSiteRequest>()
  const alias = Form.useWatch('alias', form)
  const templates = useQuery({ queryKey: siteKeys.templates(type), queryFn: () => listSiteTemplates(type), enabled: open })
  const needsApproval = entitlements.data?.siteCreation === 'approval' && !entitlements.data.canAdministerSites
  const zones = useMemo(() => timeZones(), [])

  const debouncedAlias = useDebouncedValue(alias ?? '')
  // SP-053: the label is chosen when the site is made (also in Site settings › Site information).
  const labels = useQuery({ queryKey: ['labels'], queryFn: listLabels, enabled: open })
  const aliasCheck = useQuery({ queryKey: ['sites', 'alias-check', debouncedAlias], queryFn: () => checkAlias(debouncedAlias), enabled: !!debouncedAlias, staleTime: 5_000 })
  const aliasState = {
    checking: !!alias && (alias !== debouncedAlias || aliasCheck.isFetching),
    available: alias && alias === debouncedAlias ? aliasCheck.data?.available : undefined,
    problem: aliasCheck.data?.problem,
  }

  const create = useApiMutation((body: CreateSiteRequest) => createSite(body), {
    invalidate: [siteKeys.all],
    onSuccess: (r) => {
      if (r.alias) {
        onClose()
        navigate(`/sites/${r.alias}`)
      } else setRequested(true)
    },
  })

  const reset = () => {
    setStep(0)
    setTemplate(undefined)
    setAliasTouched(false)
    setRequested(false)
    form.resetFields()
  }
  const close = () => {
    reset()
    onClose()
  }

  const submit = (v: CreateSiteRequest) =>
    create.mutate({ ...v, type, templateCode: template, privacy: v.privacy ?? 'private', language: v.language ?? 'en' })

  return (
    <Modal
      open={open}
      title={t('sites.create.title')}
      width={760}
      onCancel={close}
      destroyOnHidden
      okText={step < 2 ? t('sites.create.next') : needsApproval ? t('sites.create.sendRequest') : t('sites.create.create')}
      cancelText={step > 0 && !requested ? t('sites.create.back') : t('common.cancel')}
      onOk={() => (requested ? close() : step < 2 ? setStep(step + 1) : form.submit())}
      okButtonProps={{ loading: create.isPending, disabled: step === 1 && !template, hidden: requested }}
      cancelButtonProps={{ onClick: () => (step > 0 && !requested ? setStep(step - 1) : close()) }}
    >
      {requested ? (
        <Result status="success" title={t('sites.create.requestSent')} subTitle={t('sites.create.requestSentHint')} />
      ) : (
        <>
          <Steps size="small" current={step} style={{ marginBottom: 16 }} items={[{ title: t('sites.create.stepType') }, { title: t('sites.create.stepTemplate') }, { title: t('sites.create.stepDetails') }]} />
          {step === 0 && (
            <Radio.Group value={type} onChange={(e) => (setType(e.target.value as SiteType), setTemplate(undefined))} style={{ width: '100%' }}>
              <Row gutter={[16, 16]}>
                {(['team', 'communication'] as const).map((k) => (
                  <Col xs={24} sm={12} key={k}>
                    <Radio.Button value={k} style={{ height: 'auto', width: '100%', padding: 16, whiteSpace: 'normal' }}>
                      <Space align="start">
                        {k === 'team' ? <TeamOutlined style={{ fontSize: 28 }} /> : <NotificationOutlined style={{ fontSize: 28 }} />}
                        <div>
                          <Typography.Text strong>{t(`sites.types.${k}`)}</Typography.Text>
                          <div style={{ lineHeight: 1.4 }}>{t(`sites.types.${k}Hint`)}</div>
                        </div>
                      </Space>
                    </Radio.Button>
                  </Col>
                ))}
              </Row>
            </Radio.Group>
          )}
          {step === 1 && (
            <Row gutter={[12, 12]}>
              {(templates.data ?? []).map((tp) => (
                <Col xs={24} sm={12} md={8} key={tp.id}>
                  <Card
                    size="small"
                    className={tp.code === template ? 'bs-template-card bs-template-card-selected' : 'bs-template-card'}
                    onClick={() => setTemplate(tp.code)}
                    role="radio"
                    aria-checked={tp.code === template}
                    tabIndex={0}
                    onKeyDown={(e) => (e.key === 'Enter' || e.key === ' ') && setTemplate(tp.code)}
                  >
                    <Typography.Text strong>{tp.isBuiltIn ? t(`sites.templates.${tp.code}.name`, { defaultValue: tp.name }) : tp.name}</Typography.Text>
                    <div style={{ fontSize: 12, marginTop: 4 }}>
                      {tp.isBuiltIn ? t(`sites.templates.${tp.code}.description`, { defaultValue: tp.description }) : tp.description}
                    </div>
                  </Card>
                </Col>
              ))}
            </Row>
          )}
          {step === 2 && (
            <Form
              form={form}
              layout="vertical"
              onFinish={submit}
              initialValues={{ privacy: 'private', language: i18n.language === 'vi' ? 'vi' : 'en', timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone }}
              onValuesChange={(changed: Partial<CreateSiteRequest>) => {
                if ('title' in changed && !aliasTouched) form.setFieldValue('alias', suggestAlias(changed.title ?? ''))
                if ('alias' in changed) setAliasTouched(true)
              }}
            >
              <Form.Item name="title" label={t('sites.create.name')} rules={[{ required: true, message: t('sites.create.nameRequired') }, { max: 255 }]}>
                <Input autoFocus />
              </Form.Item>
              <Form.Item
                name="alias"
                label={t('sites.create.address')}
                extra={t('sites.create.addressHint')}
                validateStatus={aliasState.checking ? 'validating' : aliasState.available === false ? 'error' : aliasState.available ? 'success' : undefined}
                help={aliasState.available === false ? aliasState.problem : undefined}
                rules={[{ required: true, message: t('sites.create.addressRequired') }]}
                hasFeedback
              >
                <AddonInput addonBefore="/sites/" prefix={<GlobalOutlined />} />
              </Form.Item>
              <Form.Item name="description" label={t('sites.create.description')}>
                <Input.TextArea rows={2} maxLength={2000} />
              </Form.Item>
              <Row gutter={16}>
                <Col xs={24} sm={8}>
                  <Form.Item name="privacy" label={t('sites.create.privacy')}>
                    <Select options={[{ value: 'private', label: t('sites.privacy.private') }, { value: 'public', label: t('sites.privacy.public') }]} />
                  </Form.Item>
                </Col>
                <Col xs={24} sm={8}>
                  <Form.Item name="language" label={t('sites.create.language')}>
                    <Select showSearch options={LANGUAGE_OPTIONS.map((l) => ({ value: l, label: t(`sites.languages.${l}`) }))} />
                  </Form.Item>
                </Col>
                <Col xs={24} sm={8}>
                  <Form.Item name="timeZone" label={t('sites.create.timeZone')}>
                    <Select showSearch options={zones.map((z) => ({ value: z, label: z }))} />
                  </Form.Item>
                </Col>
              </Row>
              {(labels.data ?? []).length > 0 && (
                <Form.Item name="classificationLabelId" label={t('sites.create.classification')} extra={t('sites.create.classificationHint')}>
                  <Select allowClear options={(labels.data ?? []).map((l) => ({ value: l.id, label: l.name }))} />
                </Form.Item>
              )}
              {needsApproval && (
                <>
                  <Alert type="info" showIcon title={t('sites.create.approvalNeeded')} style={{ marginBottom: 12 }} />
                  <Form.Item name="reason" label={t('sites.create.reason')}>
                    <Input.TextArea rows={2} maxLength={2000} />
                  </Form.Item>
                </>
              )}
            </Form>
          )}
        </>
      )}
    </Modal>
  )
}

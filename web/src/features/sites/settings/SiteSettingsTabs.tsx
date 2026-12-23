import { useState } from 'react'
import { Alert, App, Button, Card, Checkbox, Col, Form, Input, InputNumber, Radio, Row, Select, Space, Switch, Table, Tag, Typography, Upload } from 'antd'
import { UploadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { uploadSmallFile } from '@/api/comments'
import { listLabels } from '@/api/labels'
import { orgAssets } from '@/api/siteAdmin'
import {
  applySiteTemplate,
  changeSiteAddress,
  deleteSite,
  listSiteTemplates,
  listTemplateRuns,
  listThemes,
  setSiteLock,
  siteKeys,
  updateSiteInfo,
  updateSiteLook,
  updateSiteRegional,
  type Site,
  type SiteFontPackage,
  type SiteFonts,
  type SiteFooter,
  type SiteHeader,
  type SiteLockState,
  type SiteRegional,
  type TemplateRun,
} from '@/api/sites'
import { useApiMutation } from '@/hooks/useApiMutation'
import { ImagePickerButton } from '../ImagePicker'
import { FONT_PACKAGES, fontFamilies } from '../siteFonts'
import { formatDateTime } from '@/utils/format'

const LANGS = ['en', 'vi', 'fr', 'de', 'es', 'it', 'pt', 'ja', 'ko', 'zh', 'th', 'id', 'ms', 'ar', 'he', 'ru']

export function SiteInfoTab({ site }: { site: Site }) {
  const { t } = useTranslation()
  const labels = useQuery({ queryKey: ['labels'], queryFn: listLabels })
  const save = useApiMutation((v: { title: string; description?: string; privacy: Site['privacy']; classificationLabelId?: string | null }) => updateSiteInfo(site.id, v), {
    successMessage: t('sites.settings.saved'),
    invalidate: [siteKeys.all],
  })
  return (
    <Form
      layout="vertical"
      style={{ maxWidth: 640 }}
      disabled={!site.rights.manage}
      initialValues={{ title: site.title, description: site.description, privacy: site.privacy, classificationLabelId: site.classificationLabelId }}
      onFinish={save.mutate}
    >
      <Form.Item name="title" label={t('sites.create.name')} rules={[{ required: true, message: t('sites.create.nameRequired') }, { max: 255 }]}>
        <Input />
      </Form.Item>
      <Form.Item name="description" label={t('sites.create.description')}>
        <Input.TextArea rows={3} maxLength={2000} />
      </Form.Item>
      <Form.Item name="privacy" label={t('sites.create.privacy')} extra={t('sites.settings.privacyHint')}>
        <Radio.Group options={[{ value: 'private', label: t('sites.privacy.private') }, { value: 'public', label: t('sites.privacy.public') }]} />
      </Form.Item>
      <Form.Item name="classificationLabelId" label={t('sites.settings.classification')}>
        <Select allowClear options={(labels.data ?? []).map((l) => ({ value: l.id, label: l.name }))} />
      </Form.Item>
      <Button type="primary" htmlType="submit" loading={save.isPending}>
        {t('common.save')}
      </Button>
    </Form>
  )
}

function Swatch({ colors }: { colors: string[] }) {
  return (
    <span className="bs-theme-swatch" aria-hidden>
      {colors.map((c, i) => (
        <span key={i} style={{ background: c }} />
      ))}
    </span>
  )
}

/** "Thay đổi giao diện" (S-102, S-103, S-104): theme, header layout and background, logo, footer. */
/** SP-025: a built-in font package, or font files of the organisation for the headings and the text. */
function FontsCard({ fonts, onChange, disabled, fromHub }: { fonts: SiteFonts; onChange: (f: SiteFonts) => void; disabled: boolean; fromHub: boolean }) {
  const { t } = useTranslation()
  const files = useQuery({ queryKey: ['org-assets', 'fonts'], queryFn: () => orgAssets('fonts') })
  const families = fontFamilies(fonts)
  const pick = (key: 'headingFileId' | 'bodyFileId', label: string) => {
    const id = fonts[key]
    const options = (files.data ?? []).map((f) => ({ value: f.id, label: f.name }))
    if (id && !files.isLoading && !options.some((o) => o.value === id)) options.push({ value: id, label: t('sites.look.fontUnavailable') })
    return (
      <Select allowClear disabled={disabled} loading={files.isLoading} style={{ width: 240, maxWidth: '100%' }} value={id ?? undefined} placeholder={label} aria-label={label}
        options={options} onChange={(v: string | undefined) => onChange({ ...fonts, [key]: v ?? null })} />
    )
  }
  return (
    <Card size="small" title={t('sites.look.fonts')}>
      <Space orientation="vertical" style={{ width: '100%' }}>
        {fromHub && <Alert type="info" showIcon title={t('sites.look.fontsFromHub')} />}
        <Select<SiteFontPackage>
          disabled={disabled}
          style={{ width: 320, maxWidth: '100%' }}
          value={fonts.package}
          onChange={(v) => onChange({ ...fonts, package: v })}
          options={(Object.keys(FONT_PACKAGES) as SiteFontPackage[]).map((p) => ({ value: p, label: t(`sites.look.fontPackages.${p}`) }))}
          optionRender={(o) => <span style={{ fontFamily: FONT_PACKAGES[o.value as SiteFontPackage].heading }}>{o.label}</span>}
          aria-label={t('sites.look.fontPackage')}
        />
        {((files.data ?? []).length > 0 || fonts.headingFileId || fonts.bodyFileId) && (
          <Space wrap>
            {pick('headingFileId', t('sites.look.headingFont'))}
            {pick('bodyFileId', t('sites.look.bodyFont'))}
          </Space>
        )}
        <div className="bs-font-preview">
          <div style={{ fontFamily: families.heading, fontSize: 20, fontWeight: 600 }}>{t('sites.look.fontSampleHeading')}</div>
          <div style={{ fontFamily: families.body }}>{t('sites.look.fontSampleText')}</div>
        </div>
      </Space>
    </Card>
  )
}

export function SiteLookTab({ site }: { site: Site }) {
  const { t } = useTranslation()
  const themes = useQuery({ queryKey: siteKeys.themes(false), queryFn: () => listThemes(false) })
  const [themeId, setThemeId] = useState(site.theme.id)
  const [header, setHeader] = useState<SiteHeader>(site.header)
  const [footer, setFooter] = useState<SiteFooter>(site.footer)
  const [logoFileId, setLogoFileId] = useState<string | null | undefined>(site.logoFileId)
  // While joined to a hub the site shows the hub's fonts: they are not the site's own to save.
  const fromHub = !!site.hub && site.hub.id !== site.id
  const [fonts, setFonts] = useState<SiteFonts>(site.fonts ?? { package: 'default' })
  const own = { package: fonts.package, headingFileId: fonts.headingFileId, bodyFileId: fonts.bodyFileId }
  const save = useApiMutation(() => updateSiteLook(site.id, { themeId, logoFileId, header, footer, fonts: fromHub ? undefined : own }), {
    successMessage: t('sites.settings.saved'),
    invalidate: [siteKeys.all],
  })
  const upload = async (file: File, set: (id: string) => void) => {
    const r = await uploadSmallFile(file, site.spaceId, site.assetsLibraryId ?? null)
    set(r.fileId)
    return false
  }
  const disabled = !site.rights.design
  return (
    <Space orientation="vertical" size={16} style={{ width: '100%', maxWidth: 820 }}>
      <Card size="small" title={t('sites.look.theme')}>
        <Radio.Group value={themeId} onChange={(e) => setThemeId(e.target.value as string)} disabled={disabled}>
          <Row gutter={[12, 12]}>
            {(themes.data ?? []).map((th) => (
              <Col key={th.id} xs={12} sm={8} md={6}>
                <Radio value={th.id}>
                  <Space size={6}>
                    <Swatch colors={[th.palette.primary, th.palette.accent, th.palette.soft, th.palette.background]} />
                    {th.name}
                  </Space>
                </Radio>
              </Col>
            ))}
          </Row>
        </Radio.Group>
      </Card>
      <FontsCard fonts={fonts} onChange={setFonts} disabled={disabled || fromHub} fromHub={fromHub} />
      <Card size="small" title={t('sites.look.header')}>
        <Space orientation="vertical" style={{ width: '100%' }}>
          <Radio.Group
            disabled={disabled}
            value={header.layout}
            optionType="button"
            onChange={(e) => setHeader({ ...header, layout: e.target.value as SiteHeader['layout'] })}
            options={(['minimal', 'compact', 'standard', 'extended'] as const).map((l) => ({ value: l, label: t(`sites.look.layouts.${l}`) }))}
          />
          <Space wrap>
            <Select
              disabled={disabled}
              style={{ width: 200 }}
              value={header.background.kind === 'theme' ? header.background.themeColor : header.background.kind}
              onChange={(v: string) =>
                setHeader({
                  ...header,
                  background: v === 'none' || v === 'image' ? { ...header.background, kind: v } : { ...header.background, kind: 'theme', themeColor: v as SiteHeader['background']['themeColor'] },
                })
              }
              options={['none', 'neutral', 'soft', 'strong', 'image'].map((v) => ({ value: v, label: t(`sites.look.backgrounds.${v}`) }))}
              aria-label={t('sites.look.background')}
            />
            {header.background.kind === 'image' && (
              <>
                <Upload accept="image/*" showUploadList={false} beforeUpload={(f) => upload(f, (id) => setHeader({ ...header, background: { ...header.background, imageFileId: id } }))}>
                  <Button icon={<UploadOutlined />} disabled={disabled}>
                    {header.background.imageFileId ? t('sites.look.changeImage') : t('sites.look.uploadImage')}
                  </Button>
                </Upload>
                <ImagePickerButton site={site} disabled={disabled} onPick={(id) => setHeader({ ...header, background: { ...header.background, imageFileId: id } })} />
                <span>{t('sites.look.overlay')}</span>
                <InputNumber min={0} max={100} value={header.background.overlay} onChange={(v) => setHeader({ ...header, background: { ...header.background, overlay: v ?? 0 } })} />
                <span>{t('sites.look.focal')}</span>
                <InputNumber min={0} max={100} value={header.background.focalX} onChange={(v) => setHeader({ ...header, background: { ...header.background, focalX: v ?? 50 } })} aria-label="X" />
                <InputNumber min={0} max={100} value={header.background.focalY} onChange={(v) => setHeader({ ...header, background: { ...header.background, focalY: v ?? 50 } })} aria-label="Y" />
              </>
            )}
          </Space>
          <Checkbox checked={header.hideTitle} disabled={disabled} onChange={(e) => setHeader({ ...header, hideTitle: e.target.checked })}>
            {t('sites.look.hideTitle')}
          </Checkbox>
          <Space wrap>
            <span>{t('sites.look.logo')}</span>
            <Upload accept="image/*" showUploadList={false} beforeUpload={(f) => upload(f, setLogoFileId)}>
              <Button icon={<UploadOutlined />} disabled={disabled}>
                {logoFileId ? t('sites.look.changeImage') : t('sites.look.uploadImage')}
              </Button>
            </Upload>
            {logoFileId && (
              <Button type="link" disabled={disabled} onClick={() => setLogoFileId(null)}>
                {t('sites.look.removeLogo')}
              </Button>
            )}
          </Space>
        </Space>
      </Card>
      <Card size="small" title={t('sites.look.navigation')}>
        <Space wrap>
          <Radio.Group
            disabled={disabled}
            value={header.navigation.orientation}
            onChange={(e) =>
              setHeader({ ...header, navigation: { ...header.navigation, orientation: e.target.value, style: e.target.value === 'vertical' ? 'cascading' : header.navigation.style } })
            }
            options={[{ value: 'horizontal', label: t('sites.look.horizontal') }, { value: 'vertical', label: t('sites.look.vertical') }]}
          />
          <Select
            disabled={disabled || header.navigation.orientation === 'vertical'}
            value={header.navigation.style}
            style={{ width: 180 }}
            onChange={(v: 'cascading' | 'mega') => setHeader({ ...header, navigation: { ...header.navigation, style: v } })}
            options={[{ value: 'cascading', label: t('sites.look.cascading') }, { value: 'mega', label: t('sites.look.mega') }]}
            aria-label={t('sites.look.menuStyle')}
          />
          <Checkbox checked={header.navigation.hidden} disabled={disabled} onChange={(e) => setHeader({ ...header, navigation: { ...header.navigation, hidden: e.target.checked } })}>
            {t('sites.look.hideNavigation')}
          </Checkbox>
        </Space>
      </Card>
      {site.type === 'communication' && (
        <Card size="small" title={t('sites.look.footer')}>
          <Space wrap>
            <Switch checked={footer.enabled} disabled={disabled} onChange={(v) => setFooter({ ...footer, enabled: v })} aria-label={t('sites.look.footerEnabled')} />
            <span>{t('sites.look.footerEnabled')}</span>
            <Radio.Group
              disabled={disabled || !footer.enabled}
              value={footer.layout}
              onChange={(e) => setFooter({ ...footer, layout: e.target.value })}
              options={[{ value: 'simple', label: t('sites.look.footerSimple') }, { value: 'extended', label: t('sites.look.footerExtended') }]}
            />
            <Input
              disabled={disabled || !footer.enabled}
              placeholder={t('sites.look.footerName')}
              value={footer.displayName ?? ''}
              maxLength={100}
              onChange={(e) => setFooter({ ...footer, displayName: e.target.value })}
              style={{ width: 240 }}
            />
            <Upload accept="image/*" showUploadList={false} beforeUpload={(f) => upload(f, (id) => setFooter({ ...footer, logoFileId: id }))}>
              <Button icon={<UploadOutlined />} disabled={disabled || !footer.enabled}>
                {t('sites.look.footerLogo')}
              </Button>
            </Upload>
          </Space>
        </Card>
      )}
      <Button type="primary" disabled={disabled} loading={save.isPending} onClick={() => save.mutate()}>
        {t('common.save')}
      </Button>
    </Space>
  )
}

const DAYS = [0, 1, 2, 3, 4, 5, 6]

/** Regional settings and languages (S-115, 6.2.8). */
export function SiteRegionalTab({ site }: { site: Site }) {
  const { t } = useTranslation()
  const [form] = Form.useForm<SiteRegional & { defaultLanguage: string; translations: string[]; titles?: Record<string, string> }>()
  const chosen = (Form.useWatch('translations', form) as string[] | undefined) ?? site.languages.translations
  const defaultLanguage = (Form.useWatch('defaultLanguage', form) as string | undefined) ?? site.languages.default
  const intl = Intl as unknown as { supportedValuesOf?: (k: string) => string[] }
  const zones = intl.supportedValuesOf?.('timeZone') ?? [site.regional.timeZone]
  const save = useApiMutation(
    (v: SiteRegional & { defaultLanguage: string; translations: string[]; titles?: Record<string, string> }) =>
      updateSiteRegional(site.id, {
        regional: { timeZone: v.timeZone, locale: v.locale, firstDayOfWeek: v.firstDayOfWeek, workDays: v.workDays, workStart: v.workStart, workEnd: v.workEnd, time24: v.time24 },
        languages: {
          default: v.defaultLanguage, translations: v.translations ?? [],
          // Titles only for the languages still chosen (the server refuses the others).
          titles: Object.fromEntries(Object.entries(v.titles ?? {}).filter(([l, title]) => (v.translations ?? []).includes(l) && l !== v.defaultLanguage && !!title?.trim())),
        },
      }),
    { successMessage: t('sites.settings.saved'), invalidate: [siteKeys.all] },
  )
  return (
    <Form
      form={form}
      layout="vertical"
      style={{ maxWidth: 640 }}
      disabled={!site.rights.manage}
      initialValues={{ ...site.regional, defaultLanguage: site.languages.default, translations: site.languages.translations, titles: site.languages.titles ?? {} }}
      onFinish={save.mutate}
    >
      <Row gutter={16}>
        <Col xs={24} sm={12}>
          <Form.Item name="timeZone" label={t('sites.create.timeZone')}>
            <Select showSearch options={zones.map((z) => ({ value: z, label: z }))} />
          </Form.Item>
        </Col>
        <Col xs={24} sm={12}>
          <Form.Item name="locale" label={t('sites.regional.locale')}>
            <Select showSearch options={['en-US', 'en-GB', 'vi-VN', 'fr-FR', 'de-DE', 'es-ES', 'ja-JP', 'ko-KR', 'zh-CN', 'th-TH', 'ar-SA', 'he-IL'].map((l) => ({ value: l, label: l }))} />
          </Form.Item>
        </Col>
        <Col xs={24} sm={12}>
          <Form.Item name="firstDayOfWeek" label={t('sites.regional.firstDay')}>
            <Select options={DAYS.map((d) => ({ value: d, label: t(`sites.regional.days.${d}`) }))} />
          </Form.Item>
        </Col>
        <Col xs={24} sm={12}>
          <Form.Item name="time24" label={t('sites.regional.time24')} valuePropName="checked">
            <Switch />
          </Form.Item>
        </Col>
      </Row>
      <Form.Item name="workDays" label={t('sites.regional.workDays')}>
        <Checkbox.Group options={DAYS.map((d) => ({ value: d, label: t(`sites.regional.days.${d}`) }))} />
      </Form.Item>
      <Space>
        <Form.Item name="workStart" label={t('sites.regional.workStart')} rules={[{ pattern: /^([01]\d|2[0-3]):[0-5]\d$/, message: 'HH:mm' }]}>
          <Input style={{ width: 100 }} />
        </Form.Item>
        <Form.Item name="workEnd" label={t('sites.regional.workEnd')} rules={[{ pattern: /^([01]\d|2[0-3]):[0-5]\d$/, message: 'HH:mm' }]}>
          <Input style={{ width: 100 }} />
        </Form.Item>
      </Space>
      <Form.Item name="defaultLanguage" label={t('sites.regional.defaultLanguage')}>
        <Select options={LANGS.map((l) => ({ value: l, label: t(`sites.languages.${l}`) }))} />
      </Form.Item>
      <Form.Item name="translations" label={t('sites.regional.translations')} extra={t('sites.regional.translationsHint')}>
        <Select mode="multiple" options={LANGS.map((l) => ({ value: l, label: t(`sites.languages.${l}`) }))} />
      </Form.Item>
      {chosen.filter((l) => l !== defaultLanguage).map((l) => (
        <Form.Item key={l} name={['titles', l]} label={t('sites.regional.titleIn', { language: t(`sites.languages.${l}`) })} rules={[{ max: 255 }]}>
          <Input placeholder={site.title} maxLength={255} />
        </Form.Item>
      ))}
      <Button type="primary" htmlType="submit" loading={save.isPending}>
        {t('common.save')}
      </Button>
    </Form>
  )
}

/** Site templates (S-108): apply one, see the log of every run. */
export function SiteTemplateTab({ site }: { site: Site }) {
  const { t } = useTranslation()
  const [templateId, setTemplateId] = useState<string>()
  const templates = useQuery({ queryKey: siteKeys.templates(site.type), queryFn: () => listSiteTemplates(site.type) })
  const runs = useQuery({ queryKey: siteKeys.templateRuns(site.id), queryFn: () => listTemplateRuns(site.id) })
  const apply = useApiMutation(() => applySiteTemplate(site.id, templateId!), {
    successMessage: (r) => (r.status === 'succeeded' ? t('sites.templateRuns.applied') : t('sites.templateRuns.appliedWithErrors')),
    invalidate: [siteKeys.all],
  })
  return (
    <Space orientation="vertical" size={16} style={{ width: '100%' }}>
      <Space wrap>
        <Select
          style={{ width: 320 }}
          placeholder={t('sites.templateRuns.choose')}
          value={templateId}
          onChange={setTemplateId}
          options={(templates.data ?? []).map((tp) => ({ value: tp.id, label: tp.isBuiltIn ? t(`sites.templates.${tp.code}.name`, { defaultValue: tp.name }) : tp.name }))}
        />
        <Button type="primary" disabled={!templateId || !site.rights.manage} loading={apply.isPending} onClick={() => apply.mutate()}>
          {t('sites.templateRuns.apply')}
        </Button>
      </Space>
      <Table<TemplateRun>
        rowKey="id"
        size="small"
        loading={runs.isLoading}
        dataSource={runs.data ?? []}
        expandable={{
          expandedRowRender: (r) => (
            <Table
              size="small"
              rowKey={(_, i) => String(i)}
              pagination={false}
              dataSource={r.log}
              columns={[
                { title: t('sites.templateRuns.action'), dataIndex: 'verb', render: (v: string) => t(`sites.templateRuns.verbs.${v}`, { defaultValue: v }) },
                { title: t('sites.templateRuns.target'), dataIndex: 'target' },
                {
                  title: t('sites.templateRuns.outcome'),
                  dataIndex: 'outcome',
                  render: (v: string) => <Tag color={v === 'done' ? 'green' : v === 'skipped' ? 'default' : 'red'}>{t(`sites.templateRuns.outcomes.${v}`)}</Tag>,
                },
                { title: t('sites.templateRuns.message'), dataIndex: 'message' },
              ]}
            />
          ),
        }}
        columns={[
          { title: t('sites.templateRuns.template'), dataIndex: 'templateName' },
          { title: t('sites.templateRuns.version'), dataIndex: 'version' },
          { title: t('sites.templateRuns.status'), dataIndex: 'status', render: (v: string) => <Tag color={v === 'succeeded' ? 'green' : 'red'}>{t(`sites.templateRuns.statuses.${v}`)}</Tag> },
          { title: t('sites.templateRuns.when'), dataIndex: 'createdAt', render: (v: string) => formatDateTime(v) },
        ]}
      />
    </Space>
  )
}

/** Owner and administrator operations (S-112, S-113, S-114). */
export function SiteDangerTab({ site }: { site: Site }) {
  const { t } = useTranslation()
  const { modal } = App.useApp()
  const navigate = useNavigate()
  const [alias, setAlias] = useState(site.alias)
  const [lock, setLock] = useState<SiteLockState>(site.lockState)
  const address = useApiMutation(() => changeSiteAddress(site.id, alias), {
    successMessage: t('sites.admin.addressChanged'),
    invalidate: [siteKeys.all],
    onSuccess: (a) => navigate(`/sites/${a}/settings`, { replace: true }),
  })
  const setLockState = useApiMutation(() => setSiteLock(site.id, lock), { successMessage: t('sites.admin.lockSaved'), invalidate: [siteKeys.all] })
  const remove = useApiMutation(() => deleteSite(site.id), { successMessage: t('sites.admin.deleted'), invalidate: [siteKeys.all], onSuccess: () => navigate('/sites') })
  return (
    <Space orientation="vertical" size={16} style={{ width: '100%', maxWidth: 720 }}>
      {site.rights.administer && (
        <>
          <Card size="small" title={t('sites.admin.address')}>
            <Typography.Paragraph type="secondary">{t('sites.admin.addressHint')}</Typography.Paragraph>
            <Space.Compact style={{ width: '100%' }}>
              <Space.Addon>/sites/</Space.Addon>
              <Input value={alias} onChange={(e) => setAlias(e.target.value.toLowerCase())} />
              <Button type="primary" disabled={alias === site.alias || site.isHub} loading={address.isPending} onClick={() => address.mutate()}>
                {t('sites.admin.changeAddress')}
              </Button>
            </Space.Compact>
          </Card>
          <Card size="small" title={t('sites.admin.lock')}>
            <Space wrap>
              <Radio.Group
                value={lock}
                onChange={(e) => setLock(e.target.value as SiteLockState)}
                options={(['none', 'read_only', 'no_access'] as const).map((s) => ({ value: s, label: t(`sites.admin.lockStates.${s}`) }))}
              />
              <Button onClick={() => setLockState.mutate()} disabled={lock === site.lockState} loading={setLockState.isPending}>
                {t('common.save')}
              </Button>
            </Space>
          </Card>
        </>
      )}
      <Card size="small" title={t('sites.admin.delete')}>
        <Alert type="warning" showIcon title={t('sites.admin.deleteHint')} style={{ marginBottom: 12 }} />
        <Button
          danger
          disabled={!site.rights.manage && !site.rights.administer}
          loading={remove.isPending}
          onClick={() =>
            modal.confirm({
              title: t('sites.admin.deleteTitle', { name: site.title }),
              okButtonProps: { danger: true },
              okText: t('sites.admin.delete'),
              cancelText: t('common.cancel'),
              onOk: () => remove.mutateAsync().catch(() => undefined),
            })
          }
        >
          {t('sites.admin.delete')}
        </Button>
      </Card>
    </Space>
  )
}

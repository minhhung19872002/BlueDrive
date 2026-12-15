import { Button, Card, DatePicker, Empty, Form, Input, InputNumber, Modal, Select, Space, Switch, Typography, Upload } from 'antd'
import { DeleteOutlined, PlusOutlined, UploadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { uploadSmallFile } from '@/api/comments'
import { orgAssets } from '@/api/siteAdmin'
import { getSiteContents, siteKeys } from '@/api/sites'
import { listUserGroups } from '@/api/users'
import { listColumns, listKeys, listViews, siteLists } from '@/api/lists'
import { listSites } from '@/api/sites'
import { getNews } from '@/api/news'
import { lookupUsers } from '@/api/users'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useFileUrl, useWebPartEnv } from './context'
import { CustomPropertiesEditor, CustomWebPartPicker } from './customView'
import type { Field } from './fields'

type Props = Record<string, unknown>

function ImageField({ value, onChange, label }: { value?: string; onChange: (v: string | undefined) => void; label: string }) {
  const { site } = useWebPartEnv()
  const { t } = useTranslation()
  const url = useFileUrl(value)
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      {url && <img src={url} alt="" style={{ maxWidth: '100%', maxHeight: 120, objectFit: 'cover', borderRadius: 4 }} />}
      <Space>
        <Upload
          accept="image/*"
          showUploadList={false}
          beforeUpload={async (file) => {
            const r = await uploadSmallFile(file, site.spaceId, site.assetsLibraryId ?? null)
            onChange(r.fileId)
            return false
          }}
        >
          <Button icon={<UploadOutlined />} aria-label={label}>
            {value ? t('sites.look.changeImage') : t('sites.look.uploadImage')}
          </Button>
        </Upload>
        <OrgAssetsButton onPick={onChange} />
        {value && (
          <Button type="link" onClick={() => onChange(undefined)}>
            {t('common.delete')}
          </Button>
        )}
      </Space>
    </Space>
  )
}

/** Approved images of the organisation asset libraries (spec 7.3), trimmed to what the author may read. */
function OrgAssetsButton({ onPick }: { onPick: (fileId: string) => void }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState('')
  const assets = useQuery({ queryKey: ['org-assets', 'images', query], queryFn: () => orgAssets('images', query || undefined), enabled: open })
  return (
    <>
      <Button onClick={() => setOpen(true)}>{t('siteAdmin.tabs.assets')}</Button>
      <Modal open={open} title={t('siteAdmin.tabs.assets')} footer={null} onCancel={() => setOpen(false)} width={720}>
        <Input.Search allowClear placeholder={t('siteAdmin.assetName')} onSearch={setQuery} style={{ marginBottom: 12 }} />
        {assets.data && assets.data.length === 0 && <Empty description={t('pages.pane.noOrgAssets')} />}
        <div className="bs-asset-grid">
          {(assets.data ?? []).map((a) => (
            <button
              type="button"
              key={a.id}
              className="bs-asset"
              onClick={() => {
                onPick(a.id)
                setOpen(false)
              }}
            >
              {a.thumbnailUrl ? <img src={a.thumbnailUrl} alt="" /> : <span className="bs-asset-noimg" />}
              <span className="bs-asset-name">{a.name}</span>
            </button>
          ))}
        </div>
      </Modal>
    </>
  )
}

function FileField({ value, onChange, accept }: { value?: string; onChange: (v: string) => void; accept?: string }) {
  const { site } = useWebPartEnv()
  const { t } = useTranslation()
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      <Upload
        accept={accept}
        showUploadList={false}
        beforeUpload={async (file) => {
          const r = await uploadSmallFile(file, site.spaceId, site.assetsLibraryId ?? null)
          onChange(r.fileId)
          return false
        }}
      >
        <Button icon={<UploadOutlined />}>{t('pages.pane.uploadFile')}</Button>
      </Upload>
      <Input value={value ?? ''} onChange={(e) => onChange(e.target.value.trim())} placeholder={t('pages.pane.fileId')} />
    </Space>
  )
}

function LibraryField({ value, onChange }: { value?: string; onChange: (v: string) => void }) {
  const { site } = useWebPartEnv()
  const contents = useQuery({ queryKey: siteKeys.contents(site.id), queryFn: () => getSiteContents(site.id) })
  return <Select value={value} onChange={onChange} options={(contents.data?.libraries ?? []).map((l) => ({ value: l.id, label: l.name }))} style={{ width: '100%' }} />
}

function SiteListField({ value, onChange }: { value?: string; onChange: (v: string) => void }) {
  const { site } = useWebPartEnv()
  const lists = useQuery({ queryKey: listKeys.site(site.id), queryFn: () => siteLists(site.id) })
  return <Select value={value} onChange={onChange} options={(lists.data ?? []).map((l) => ({ value: l.id, label: l.title }))} style={{ width: '100%' }} />
}

function ListViewField({ listId, value, onChange }: { listId?: string; value?: string; onChange: (v: string | undefined) => void }) {
  const views = useQuery({ queryKey: listKeys.views(listId ?? ''), queryFn: () => listViews(listId!), enabled: !!listId })
  return <Select allowClear disabled={!listId} value={value} onChange={onChange} options={(views.data ?? []).filter((v) => !v.personal).map((v) => ({ value: v.id, label: v.name }))} style={{ width: '100%' }} />
}

function ListColumnsField({ listId, value, onChange, label }: { listId?: string; value?: string[]; onChange: (v: string[]) => void; label: string }) {
  const columns = useQuery({ queryKey: listKeys.columns(listId ?? ''), queryFn: () => listColumns(listId!), enabled: !!listId })
  return (
    <Select mode="multiple" allowClear disabled={!listId} value={value ?? []} onChange={onChange} optionFilterProp="label" aria-label={label}
      options={(columns.data ?? []).map((c) => ({ value: c.key, label: c.name }))} style={{ width: '100%' }} />
  )
}

function SitesField({ value, onChange }: { value?: string[]; onChange: (v: string[]) => void }) {
  const sites = useQuery({ queryKey: ['sites', 'all-for-picker'], queryFn: () => listSites('all') })
  return <Select mode="multiple" value={value ?? []} onChange={onChange} optionFilterProp="label" options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.title }))} style={{ width: '100%' }} />
}

/** News to pin (SharePoint "Organize"): searched among every news the editor may read; the order chosen is the order shown. */
function NewsField({ value, onChange, max }: { value?: string[]; onChange: (v: string[]) => void; max?: number }) {
  const [q, setQ] = useState('')
  const selected = value ?? []
  const found = useQuery({ queryKey: ['news', 'picker', q], queryFn: () => getNews({ source: 'all', search: q || undefined, take: 20 }) })
  const chosen = useQuery({ queryKey: ['news', 'picker', 'chosen', selected], queryFn: () => getNews({ source: 'all', take: selected.length, pinnedIds: selected }), enabled: selected.length > 0 })
  const options = new Map<string, string>(selected.map((id) => [id, id]))
  ;[...(chosen.data ?? []), ...(found.data ?? [])].forEach((n) => options.set(n.pageId, `${n.title} — ${n.siteTitle}`))
  return (
    <Select mode="multiple" allowClear showSearch filterOption={false} onSearch={setQ} value={selected} maxCount={max}
      onChange={(v: string[]) => onChange(v)} style={{ width: '100%' }} options={[...options].map(([v, l]) => ({ value: v, label: l }))} />
  )
}

function PeopleField({ value, onChange, multiple }: { value?: string | string[]; onChange: (v: unknown) => void; multiple: boolean }) {
  const [q, setQ] = useState('')
  const found = useQuery({ queryKey: ['users', 'lookup', q], queryFn: () => lookupUsers(q, 20) })
  const selected = Array.isArray(value) ? value : value ? [value] : []
  const options = new Map<string, string>(selected.map((id) => [id, id]))
  ;(found.data ?? []).forEach((u) => options.set(u.id, u.fullName))
  return (
    <Select mode={multiple ? 'multiple' : undefined} allowClear showSearch filterOption={false} onSearch={setQ} value={multiple ? selected : selected[0]} onChange={onChange}
      style={{ width: '100%' }} options={[...options].map(([v, l]) => ({ value: v, label: l }))} />
  )
}

function FieldInput({ field, value, onChange, props }: { field: Field; value: unknown; onChange: (v: unknown) => void; props?: Props }) {
  const { t } = useTranslation()
  const label = t(field.label)
  switch (field.kind) {
    case 'textarea':
      return <Input.TextArea value={(value as string) ?? ''} onChange={(e) => onChange(e.target.value)} rows={field.rows ?? 6} maxLength={field.max} aria-label={label} />
    case 'number':
      return <InputNumber value={(value as number) ?? undefined} onChange={(v) => onChange(v ?? undefined)} min={field.min} max={field.max} style={{ width: '100%' }} aria-label={label} />
    case 'switch':
      return <Switch checked={value === true} onChange={onChange} aria-label={label} />
    case 'select':
      return (
        <Select
          mode={field.multiple ? 'multiple' : undefined}
          value={value as string}
          onChange={onChange}
          aria-label={label}
          style={{ width: '100%' }}
          options={(field.options ?? []).map((o) => ({ value: o, label: t(`pages.options.${o}`, { defaultValue: o }) }))}
        />
      )
    case 'image':
      return <ImageField value={value as string | undefined} onChange={onChange} label={label} />
    case 'file':
      return <FileField value={value as string | undefined} onChange={onChange} accept={field.accept} />
    case 'library':
      return <LibraryField value={value as string | undefined} onChange={onChange} />
    case 'siteList':
      return <SiteListField value={value as string | undefined} onChange={onChange} />
    case 'listView':
      return <ListViewField listId={props?.listId as string | undefined} value={value as string | undefined} onChange={onChange} />
    case 'listColumns':
      return <ListColumnsField listId={props?.listId as string | undefined} value={value as string[] | undefined} onChange={onChange} label={label} />
    case 'sites':
      return <SitesField value={value as string[] | undefined} onChange={onChange} />
    case 'news':
      return <NewsField value={value as string[] | undefined} onChange={onChange} max={field.max} />
    case 'person':
      return <PeopleField value={value as string | undefined} onChange={onChange} multiple={false} />
    case 'people':
      return <PeopleField value={value as string[] | undefined} onChange={onChange} multiple />
    case 'datetime':
      return <DatePicker showTime value={typeof value === 'string' && value ? dayjs(value) : null} onChange={(d) => onChange(d ? d.toISOString() : undefined)} style={{ width: '100%' }} aria-label={label} />
    case 'customWebPart':
      return <CustomWebPartPicker value={value as string | undefined} onChange={onChange} />
    case 'customProps':
      return <CustomPropertiesEditor webPartKey={props?.key as string | undefined} value={value as Record<string, unknown> | undefined} onChange={onChange} />
    case 'tags':
      return <Select mode="tags" value={(value as string[]) ?? []} onChange={onChange} style={{ width: '100%' }} aria-label={label} />
    default:
      return <Input value={(value as string) ?? ''} onChange={(e) => onChange(e.target.value)} maxLength={field.max} aria-label={label} />
  }
}

function ListField({ field, value, onChange }: { field: Field; value: unknown; onChange: (v: unknown) => void }) {
  const { t } = useTranslation()
  const items = (Array.isArray(value) ? value : []) as Props[]
  const set = (i: number, patch: Props) => onChange(items.map((it, j) => (j === i ? { ...it, ...patch } : it)))
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      {items.map((it, i) => (
        <Card
          key={i}
          size="small"
          title={`${t(field.itemLabel ?? 'pages.pane.item')} ${i + 1}`}
          extra={<Button size="small" type="text" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} onClick={() => onChange(items.filter((_, j) => j !== i))} />}
        >
          {(field.fields ?? []).map((f) => (
            <Form.Item key={f.key} label={t(f.label)} style={{ marginBottom: 8 }}>
              <FieldInput field={f} value={it[f.key]} onChange={(v) => set(i, { [f.key]: v })} />
            </Form.Item>
          ))}
        </Card>
      ))}
      {items.length < (field.maxItems ?? 100) && (
        <Button icon={<PlusOutlined />} onClick={() => onChange([...items, { ...(field.newItem ?? {}) }])}>
          {t('pages.pane.addItem')}
        </Button>
      )}
    </Space>
  )
}

/** The property pane of a web part (S-204): its fields, declared in the registry. */
export function PropertyPane({ fields, props, onChange }: { fields: Field[]; props: Props; onChange: (p: Props) => void }) {
  const { t } = useTranslation()
  if (fields.length === 0) return <Typography.Text type="secondary">{t('pages.pane.inline')}</Typography.Text>
  return (
    <Form layout="vertical">
      {fields.map((f) => (
        <Form.Item key={f.key} label={t(f.label)} extra={f.hint ? t(f.hint) : undefined}>
          {f.kind === 'list' ? (
            <ListField field={f} value={props[f.key]} onChange={(v) => onChange({ ...props, [f.key]: v })} />
          ) : (
            <FieldInput field={f} value={props[f.key]} onChange={(v) => onChange({ ...props, [f.key]: v })} props={props} />
          )}
        </Form.Item>
      ))}
    </Form>
  )
}

/** Audiences of a web part or a section (spec 6.2.9): groups that see it; empty = everyone. Applied on the server. */
export function AudiencePicker({ value, onChange }: { value: string[]; onChange: (v: string[]) => void }) {
  const { t } = useTranslation()
  const groups = useQuery({ queryKey: ['user-groups', 'audiences'], queryFn: () => listUserGroups({ page: 1, pageSize: 200 }) })
  return (
    <Select
      mode="multiple"
      allowClear
      value={value}
      onChange={onChange}
      style={{ width: '100%' }}
      placeholder={t('pages.pane.everyone')}
      aria-label={t('sites.nav.audiences')}
      options={(groups.data?.items ?? []).map((g) => ({ value: g.id, label: g.name }))}
    />
  )
}

import { useState } from 'react'
import { Button, Checkbox, DatePicker, Input, Rate, Select, Space, Upload } from 'antd'
import KeywordInput from '@/components/KeywordInput'
import { AddonInputNumber } from '@/components/WithAddon'
import { UploadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import dayjs from 'dayjs'
import type { ListColumn } from '@/api/lists'
import { lookupOptions } from '@/api/lists'
import { lookupUsers } from '@/api/users'
import { uploadSmallFile } from '@/api/comments'
import { getDownloadUrl } from '@/api/drive'
import { getCatalogOptions } from '@/api/catalogs'
import { TermPicker } from './MetadataTree'
import { useDebouncedValue } from '@/hooks/useDebouncedValue'

export interface FieldEnv {
  listId: string
  spaceId: string
  assetsLibraryId?: string | null
  /** Names already known (people) and titles (lookups), to label current values before any search. */
  people: Record<string, string>
  lookups: Record<string, Record<string, unknown>>
}

function PersonInput({ column, value, onChange, env }: { column: ListColumn; value: unknown; onChange: (v: unknown) => void; env: FieldEnv }) {
  const { t } = useTranslation()
  const [q, setQ] = useState('')
  const term = useDebouncedValue(q)
  const found = useQuery({ queryKey: ['users', 'lookup', term], queryFn: () => lookupUsers(term, 20) })
  const ids = Array.isArray(value) ? (value as string[]) : typeof value === 'string' ? [value] : []
  const options = new Map<string, string>(ids.map((id) => [id, env.people[id] ?? id]))
  found.data?.forEach((u) => options.set(u.id, u.fullName))
  return (
    <Select
      mode={column.multi ? 'multiple' : undefined}
      allowClear
      showSearch
      filterOption={false}
      onSearch={setQ}
      value={column.multi ? ids : ids[0]}
      onChange={(v) => onChange(v ?? null)}
      placeholder={t('lists.field.searchPerson')}
      options={[...options].map(([id, name]) => ({ value: id, label: name }))}
      style={{ width: '100%' }}
      aria-label={column.name}
    />
  )
}

function LookupInput({ column, value, onChange, env }: { column: ListColumn; value: unknown; onChange: (v: unknown) => void; env: FieldEnv }) {
  const { t } = useTranslation()
  const [q, setQ] = useState('')
  const term = useDebouncedValue(q)
  const found = useQuery({ queryKey: ['lists', env.listId, 'lookup', column.key, term], queryFn: () => lookupOptions(env.listId, column.key, term) })
  const ids = Array.isArray(value) ? (value as string[]) : typeof value === 'string' ? [value] : []
  const shown = column.lookupColumn ?? 'title'
  const options = new Map<string, string>(ids.map((id) => [id, String(env.lookups[id]?.[shown] ?? id)]))
  found.data?.forEach((o) => options.set(o.id, o.title || `#${o.number}`))
  return (
    <Select
      mode={column.multi ? 'multiple' : undefined}
      allowClear
      showSearch
      filterOption={false}
      onSearch={setQ}
      value={column.multi ? ids : ids[0]}
      onChange={(v) => onChange(v ?? null)}
      placeholder={t('lists.field.searchItem')}
      options={[...options].map(([id, title]) => ({ value: id, label: title }))}
      style={{ width: '100%' }}
      aria-label={column.name}
    />
  )
}

/** Catalog and term columns: the items of the column's catalog (the term store of Phase 6 builds on catalogs). */
function CatalogInput({ column, value, onChange }: { column: ListColumn; value: unknown; onChange: (v: unknown) => void }) {
  const options = useQuery({ queryKey: ['catalogs', 'options'], queryFn: getCatalogOptions, staleTime: 60_000 })
  const catalogId = column.type === 'term' ? column.termSetId : column.catalogId
  const items = options.data?.find((c) => c.id === catalogId)?.items.filter((i) => i.isActive) ?? []
  const ids = Array.isArray(value) ? (value as string[]) : typeof value === 'string' ? [value] : []
  return (
    <Select
      mode={column.multi ? 'multiple' : undefined}
      allowClear
      showSearch
      optionFilterProp="label"
      loading={options.isLoading}
      value={column.multi ? ids : ids[0]}
      onChange={(v) => onChange(v ?? null)}
      options={items.map((i) => ({ value: i.id, label: i.name }))}
      style={{ width: '100%' }}
      aria-label={column.name}
    />
  )
}

/** A file's picture (images of image columns and gallery cards), through a short-lived download link. */
export function ImageThumb({ fileId, width = 64, height = 48 }: { fileId: string; width?: number | string; height?: number }) {
  const url = useQuery({ queryKey: ['file-url', fileId], queryFn: () => getDownloadUrl(fileId, true), staleTime: 4 * 60_000 })
  return url.data ? <img src={url.data.url} alt="" style={{ width, height, objectFit: 'cover', borderRadius: 4, display: 'block' }} /> : <div style={{ width, height }} />
}

function ImageInput({ column, value, onChange, env }: { column: ListColumn; value: unknown; onChange: (v: unknown) => void; env: FieldEnv }) {
  const { t } = useTranslation()
  return (
    <Space>
      {typeof value === 'string' && <ImageThumb fileId={value} />}
      <Upload
        accept="image/*"
        showUploadList={false}
        beforeUpload={async (file) => {
          const r = await uploadSmallFile(file, env.spaceId, env.assetsLibraryId ?? null)
          onChange(r.fileId)
          return false
        }}
      >
        <Button icon={<UploadOutlined />} aria-label={column.name}>
          {value ? t('lists.field.changeImage') : t('lists.field.uploadImage')}
        </Button>
      </Upload>
      {value != null && (
        <Button type="link" onClick={() => onChange(null)}>
          {t('common.delete')}
        </Button>
      )}
    </Space>
  )
}

/** The input of a column type (shared by the item form, the grid and the shared form). Calculated columns are read only. */
export default function FieldInput({ column, value, onChange, env, autoFocus }: {
  column: ListColumn
  value: unknown
  onChange: (v: unknown) => void
  env: FieldEnv
  autoFocus?: boolean
}) {
  const { t } = useTranslation()
  const common = { 'aria-label': column.name, autoFocus }
  switch (column.type) {
    case 'multiline_text':
      return <Input.TextArea {...common} rows={4} maxLength={2000} value={(value as string) ?? ''} onChange={(e) => onChange(e.target.value || null)} />
    case 'number':
    case 'currency':
      return (
        <AddonInputNumber
          {...common}
          style={{ width: '100%' }}
          value={typeof value === 'number' ? value : null}
          onChange={(v) => onChange(v ?? null)}
          addonAfter={column.type === 'currency' ? column.currency ?? undefined : undefined}
          decimalSeparator={undefined}
        />
      )
    case 'rating':
      return <Rate value={typeof value === 'number' ? value : 0} onChange={(v) => onChange(v || null)} aria-label={column.name} />
    case 'date_time':
      return (
        <DatePicker
          {...common}
          showTime={{ format: 'HH:mm' }}
          style={{ width: '100%' }}
          value={typeof value === 'string' ? dayjs(value) : null}
          onChange={(d) => onChange(d ? d.toISOString() : null)}
        />
      )
    case 'boolean':
      return (
        <Checkbox checked={value === true} onChange={(e) => onChange(e.target.checked)} aria-label={column.name}>
          {value === true ? t('lists.yes') : t('lists.no')}
        </Checkbox>
      )
    case 'choice':
      return <Select {...common} allowClear style={{ width: '100%' }} value={(value as string) ?? undefined} onChange={(v) => onChange(v ?? null)} options={column.choices.map((c) => ({ value: c, label: c }))} />
    case 'multi_choice':
      return <Select {...common} mode="multiple" allowClear style={{ width: '100%' }} value={(value as string[]) ?? []} onChange={(v) => onChange(v.length ? v : null)} options={column.choices.map((c) => ({ value: c, label: c }))} />
    case 'tags':
      return <KeywordInput label={column.name} autoFocus={autoFocus} value={(value as string[]) ?? []} onChange={onChange} />
    case 'person':
      return <PersonInput column={column} value={value} onChange={onChange} env={env} />
    case 'lookup':
      return <LookupInput column={column} value={value} onChange={onChange} env={env} />
    case 'image':
      return <ImageInput column={column} value={value} onChange={onChange} env={env} />
    case 'term':
      return column.termSetId ? <TermPicker setId={column.termSetId} value={value as string | string[] | null} onChange={onChange} multiple={column.multi} label={column.name} /> : null
    case 'catalog':
      return <CatalogInput column={column} value={value} onChange={onChange} />
    case 'calculated':
      return <Input value={value == null ? '' : String(value)} readOnly aria-label={column.name} />
    case 'location':
      return <Input {...common} maxLength={255} placeholder={t('lists.location.placeholder')} value={(value as string) ?? ''} onChange={(e) => onChange(e.target.value || null)} />
    case 'link':
      return <Input {...common} type="url" placeholder="https://" value={(value as string) ?? ''} onChange={(e) => onChange(e.target.value.trim() || null)} />
    default:
      return <Input {...common} maxLength={255} value={(value as string) ?? ''} onChange={(e) => onChange(e.target.value || null)} />
  }
}

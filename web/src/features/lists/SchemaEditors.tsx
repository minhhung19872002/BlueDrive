import { useState } from 'react'
import { Button, Checkbox, Col, Form, Input, InputNumber, Modal, Radio, Row, Select, Space, Switch, Typography } from 'antd'
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { listCatalogs } from '@/api/catalogs'
import {
  listColumns, listKeys, saveColumn, saveView, siteLists,
  type ColumnInput, type ColumnType, type FilterOp, type ListColumn, type ListFilter, type ListView, type RowFormatRule, type SiteListInfo, type ViewInput, type ViewKind,
} from '@/api/lists'
import { useApiMutation } from '@/hooks/useApiMutation'
import { COLOR_NAMES, COLOR_TOKENS, COLUMN_TYPES, fieldOptions } from './listDisplay'

const RESULT_TYPES: ColumnType[] = ['text', 'number', 'currency', 'date_time', 'boolean']

function ColorSelect({ value, onChange, label }: { value?: string; onChange: (v: string | undefined) => void; label: string }) {
  return (
    <Select
      allowClear
      value={value}
      onChange={onChange}
      aria-label={label}
      style={{ width: 150 }}
      options={COLOR_NAMES.map((c) => ({
        value: c,
        label: (
          <Space>
            <span className="bs-color-dot" style={{ background: COLOR_TOKENS[c].bg, width: 14, height: 14, display: 'inline-block' }} />
            {c}
          </Space>
        ),
      }))}
    />
  )
}

/** Add or change a column of a list (spec 6.4.2): the settings each type has. */
export function ColumnEditor({ list, column, onClose }: { list: SiteListInfo; column: ListColumn | null; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [c, setC] = useState<ColumnInput>(() => column ?? {
    name: '', type: 'text', required: false, unique: false, choices: [], isIndexed: false, lookupExtra: [], lookupDelete: 'restrict', multi: false, hidden: false,
  })
  const set = (patch: Partial<ColumnInput>) => setC((x) => ({ ...x, ...patch }))
  const lists = useQuery({ queryKey: listKeys.site(list.siteId), queryFn: () => siteLists(list.siteId), enabled: c.type === 'lookup' })
  const targetColumns = useQuery({ queryKey: listKeys.columns(c.lookupListId ?? ''), queryFn: () => listColumns(c.lookupListId!), enabled: c.type === 'lookup' && !!c.lookupListId })
  const catalogs = useQuery({ queryKey: ['catalogs', 'all', list.siteId], queryFn: () => listCatalogs(undefined, list.siteId), enabled: c.type === 'catalog' || c.type === 'term' })
  const save = useApiMutation(() => saveColumn(list.id, c, column?.id), {
    successMessage: t('lists.columns.saved'),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['lists', list.id] })
      onClose()
    },
  })
  const isSystem = column?.system === true
  const choiceLike = c.type === 'choice' || c.type === 'multi_choice'
  return (
    <Modal open width={640} title={column ? t('lists.columns.edit') : t('lists.columns.add')} onCancel={onClose} onOk={() => save.mutate()} okText={t('common.save')}
      confirmLoading={save.isPending} okButtonProps={{ disabled: !c.name.trim() }}>
      <Form layout="vertical">
        <Row gutter={12}>
          <Col xs={24} md={14}>
            <Form.Item label={t('lists.columns.name')} required>
              <Input value={c.name} maxLength={255} onChange={(e) => set({ name: e.target.value })} autoFocus />
            </Form.Item>
          </Col>
          <Col xs={24} md={10}>
            <Form.Item label={t('lists.columns.type')}>
              <Select value={c.type} disabled={isSystem} onChange={(type: ColumnType) => set({ type, multi: false })} options={COLUMN_TYPES.map((x) => ({ value: x, label: t(`lists.types.${x}`) }))} />
            </Form.Item>
          </Col>
        </Row>
        <Form.Item label={t('lists.columns.description')}>
          <Input.TextArea rows={2} maxLength={1000} value={c.description ?? ''} onChange={(e) => set({ description: e.target.value })} />
        </Form.Item>
        {choiceLike && (
          <Form.Item label={t('lists.columns.choices')} required>
            <Space orientation="vertical" style={{ width: '100%' }}>
              {c.choices.map((ch, i) => (
                <Space key={i}>
                  <Input value={ch} onChange={(e) => set({ choices: c.choices.map((x, j) => (j === i ? e.target.value : x)) })} aria-label={t('lists.columns.choice')} />
                  <ColorSelect label={t('lists.columns.color')} value={c.format?.choiceColors?.[ch]} onChange={(v) => {
                    const colors = { ...(c.format?.choiceColors ?? {}) }
                    if (v) colors[ch] = v
                    else delete colors[ch]
                    set({ format: { ...(c.format ?? {}), choiceColors: colors } })
                  }} />
                  <Button type="text" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} onClick={() => set({ choices: c.choices.filter((_, j) => j !== i) })} />
                </Space>
              ))}
              <Button icon={<PlusOutlined />} onClick={() => set({ choices: [...c.choices, ''] })}>{t('lists.columns.addChoice')}</Button>
            </Space>
          </Form.Item>
        )}
        {c.type === 'currency' && (
          <Form.Item label={t('lists.columns.currency')} extra="ISO 4217">
            <Input style={{ width: 120 }} maxLength={3} value={c.currency ?? 'VND'} onChange={(e) => set({ currency: e.target.value.toUpperCase() })} />
          </Form.Item>
        )}
        {(c.type === 'number' || c.type === 'currency') && (
          <Form.Item label={t('lists.columns.dataBar')}>
            <Space>
              <Switch checked={!!c.format?.dataBar} onChange={(on) => set({ format: { ...(c.format ?? {}), dataBar: on ? { max: 100, color: 'blue' } : undefined } })} />
              {c.format?.dataBar && (
                <>
                  <InputNumber min={1} value={c.format.dataBar.max} onChange={(v) => set({ format: { ...c.format, dataBar: { ...c.format!.dataBar!, max: v ?? 100 } } })} aria-label={t('lists.columns.dataBarMax')} />
                  <ColorSelect label={t('lists.columns.color')} value={c.format.dataBar.color} onChange={(v) => set({ format: { ...c.format, dataBar: { ...c.format!.dataBar!, color: v ?? 'blue' } } })} />
                </>
              )}
            </Space>
          </Form.Item>
        )}
        {c.type === 'calculated' && (
          <>
            <Form.Item label={t('lists.columns.formula')} required extra={t('lists.columns.formulaHint')}>
              <Input.TextArea rows={3} className="bs-mono" value={c.formula ?? ''} onChange={(e) => set({ formula: e.target.value })} placeholder="=[Qty]*[Price]" />
            </Form.Item>
            <Form.Item label={t('lists.columns.resultType')}>
              <Select value={c.resultType ?? 'text'} onChange={(v: ColumnType) => set({ resultType: v })} options={RESULT_TYPES.map((x) => ({ value: x, label: t(`lists.types.${x}`) }))} />
            </Form.Item>
          </>
        )}
        {c.type === 'lookup' && (
          <Row gutter={12}>
            <Col xs={24} md={12}>
              <Form.Item label={t('lists.columns.lookupList')} required>
                <Select value={c.lookupListId ?? undefined} onChange={(v) => set({ lookupListId: v, lookupColumn: 'title', lookupExtra: [] })} options={(lists.data ?? []).map((l) => ({ value: l.id, label: l.title }))} />
              </Form.Item>
            </Col>
            <Col xs={24} md={12}>
              <Form.Item label={t('lists.columns.lookupColumn')}>
                <Select value={c.lookupColumn ?? 'title'} onChange={(v) => set({ lookupColumn: v })} options={[{ value: 'id', label: 'ID' }, ...(targetColumns.data ?? []).map((x) => ({ value: x.key, label: x.name }))]} />
              </Form.Item>
            </Col>
            <Col span={24}>
              <Form.Item label={t('lists.columns.lookupExtra')}>
                <Select mode="multiple" value={c.lookupExtra} onChange={(v) => set({ lookupExtra: v })} options={(targetColumns.data ?? []).filter((x) => x.key !== c.lookupColumn).map((x) => ({ value: x.key, label: x.name }))} />
              </Form.Item>
              <Form.Item label={t('lists.columns.lookupDelete')}>
                <Radio.Group value={c.lookupDelete} onChange={(e) => set({ lookupDelete: e.target.value })}>
                  <Radio value="restrict">{t('lists.columns.restrict')}</Radio>
                  <Radio value="cascade">{t('lists.columns.cascade')}</Radio>
                </Radio.Group>
              </Form.Item>
            </Col>
          </Row>
        )}
        {(c.type === 'catalog' || c.type === 'term') && (
          <Form.Item label={c.type === 'term' ? t('lists.columns.termSet') : t('lists.columns.catalog')} required>
            <Select
              value={(c.type === 'term' ? c.termSetId : c.catalogId) ?? undefined}
              onChange={(v) => set(c.type === 'term' ? { termSetId: v } : { catalogId: v })}
              options={(catalogs.data ?? []).map((x) => ({ value: x.id, label: x.name }))}
            />
          </Form.Item>
        )}
        <Space wrap size={16}>
          {c.type !== 'calculated' && <Checkbox checked={c.required} disabled={isSystem} onChange={(e) => set({ required: e.target.checked })}>{t('lists.columns.required')}</Checkbox>}
          {['text', 'number', 'currency', 'date_time', 'choice', 'person', 'lookup', 'link', 'location'].includes(c.type) && !c.multi && (
            <Checkbox checked={c.unique} onChange={(e) => set({ unique: e.target.checked })}>{t('lists.columns.unique')}</Checkbox>
          )}
          <Checkbox checked={c.isIndexed || c.unique} disabled={c.unique} onChange={(e) => set({ isIndexed: e.target.checked })}>{t('lists.columns.indexed')}</Checkbox>
          {['person', 'lookup', 'term', 'catalog'].includes(c.type) && <Checkbox checked={c.multi} onChange={(e) => set({ multi: e.target.checked })}>{t('lists.columns.multi')}</Checkbox>}
          {!isSystem && <Checkbox checked={c.hidden} onChange={(e) => set({ hidden: e.target.checked })}>{t('lists.columns.hidden')}</Checkbox>}
        </Space>
        {c.type !== 'calculated' && (
          <>
            <Typography.Title level={5} style={{ marginTop: 16 }}>{t('lists.columns.validation')}</Typography.Title>
            <Form.Item label={t('lists.columns.default')} extra={c.type === 'date_time' ? t('lists.columns.defaultToday') : c.type === 'person' ? t('lists.columns.defaultMe') : undefined}>
              <Input value={c.defaultValue == null ? '' : typeof c.defaultValue === 'string' ? c.defaultValue : JSON.stringify(c.defaultValue)}
                onChange={(e) => {
                  const raw = e.target.value
                  let v: unknown = raw === '' ? null : raw
                  if (['number', 'currency', 'rating'].includes(c.type) && raw !== '' && !Number.isNaN(Number(raw))) v = Number(raw)
                  if (c.type === 'boolean') v = raw === '' ? null : /^(true|1|yes|có)$/i.test(raw)
                  set({ defaultValue: v })
                }} />
            </Form.Item>
            <Form.Item label={t('lists.columns.validationFormula')} extra={t('lists.columns.validationHint')}>
              <Input className="bs-mono" value={c.formula ?? ''} onChange={(e) => set({ formula: e.target.value || null })} placeholder="=[Qty]>0" />
            </Form.Item>
            <Form.Item label={t('lists.columns.validationMessage')}>
              <Input maxLength={500} value={c.validationMessage ?? ''} onChange={(e) => set({ validationMessage: e.target.value || null })} />
            </Form.Item>
          </>
        )}
      </Form>
    </Modal>
  )
}

const OPS: FilterOp[] = ['eq', 'ne', 'contains', 'gt', 'ge', 'lt', 'le', 'empty', 'notempty']

function FilterRows({ value, onChange, columns }: { value: ListFilter[]; onChange: (v: ListFilter[]) => void; columns: ListColumn[] }) {
  const { t } = useTranslation()
  const fields = fieldOptions(columns, t)
  return (
    <Space orientation="vertical" style={{ width: '100%' }}>
      {value.map((f, i) => (
        <Space key={i} wrap>
          <Select style={{ width: 180 }} value={f.column} onChange={(v) => onChange(value.map((x, j) => (j === i ? { ...x, column: v } : x)))} options={fields} aria-label={t('lists.views.column')} />
          <Select style={{ width: 150 }} value={f.op} onChange={(v: FilterOp) => onChange(value.map((x, j) => (j === i ? { ...x, op: v } : x)))} options={OPS.map((o) => ({ value: o, label: t(`lists.ops.${o}`) }))} aria-label={t('lists.views.operator')} />
          {f.op !== 'empty' && f.op !== 'notempty' && (
            <Input style={{ width: 180 }} value={f.value == null ? '' : String(f.value)} placeholder={t('lists.views.valueHint')} aria-label={t('lists.views.value')}
              onChange={(e) => {
                const raw = e.target.value
                const n = Number(raw)
                const col = columns.find((c) => c.key === f.column)
                onChange(value.map((x, j) => (j === i ? { ...x, value: col && ['number', 'currency', 'rating'].includes(col.type) && raw !== '' && !Number.isNaN(n) ? n : col?.type === 'boolean' ? raw === 'true' : raw } : x)))
              }} />
          )}
          <Button type="text" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} onClick={() => onChange(value.filter((_, j) => j !== i))} />
        </Space>
      ))}
      <Button icon={<PlusOutlined />} onClick={() => onChange([...value, { column: 'title', op: 'contains', value: '' }])}>{t('lists.views.addFilter')}</Button>
    </Space>
  )
}

/** Create or change a view (spec 6.4.3): kind, columns, sort, filters, grouping (2 levels), totals, board / calendar columns, row colours. */
export function ViewEditor({ list, columns, view, onClose, onSaved }: { list: SiteListInfo; columns: ListColumn[]; view: ListView | null; onClose: () => void; onSaved: (id: string) => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [v, setV] = useState<ViewInput>(() => view ?? {
    name: '', kind: 'list', personal: !list.rights.manage, isDefault: false, columns: columns.filter((c) => !c.hidden).slice(0, 6).map((c) => c.key), sortDescending: false,
    filters: [], groupDescending: false,
  })
  const set = (patch: Partial<ViewInput>) => setV((x) => ({ ...x, ...patch }))
  const fields = fieldOptions(columns, t)
  const choiceColumns = columns.filter((c) => c.type === 'choice').map((c) => ({ value: c.key, label: c.name }))
  const dateColumns = [...columns.filter((c) => c.type === 'date_time' || (c.type === 'calculated' && c.resultType === 'date_time')).map((c) => ({ value: c.key, label: c.name })),
    { value: 'createdAt', label: t('lists.system.createdAt') }, { value: 'updatedAt', label: t('lists.system.updatedAt') }]
  const rows: RowFormatRule[] = v.format?.rows ?? []
  const save = useApiMutation(() => saveView(list.id, { ...v, filters: v.filters.filter((f) => f.column) }, view?.id), {
    successMessage: t('lists.views.saved'),
    onSuccess: (id) => {
      void qc.invalidateQueries({ queryKey: listKeys.views(list.id) })
      void qc.invalidateQueries({ queryKey: ['lists', list.id, 'items'] })
      onSaved(id)
    },
  })
  return (
    <Modal open width={760} title={view ? t('lists.views.edit') : t('lists.views.add')} onCancel={onClose} onOk={() => save.mutate()} okText={t('common.save')}
      confirmLoading={save.isPending} okButtonProps={{ disabled: !v.name.trim() || v.columns.length === 0 }}>
      <Form layout="vertical">
        <Row gutter={12}>
          <Col xs={24} md={12}>
            <Form.Item label={t('lists.views.name')} required>
              <Input value={v.name} maxLength={255} onChange={(e) => set({ name: e.target.value })} autoFocus />
            </Form.Item>
          </Col>
          <Col xs={24} md={12}>
            <Form.Item label={t('lists.views.kind')}>
              <Select value={v.kind} onChange={(kind: ViewKind) => set({ kind })} options={(['list', 'compact', 'gallery', 'board', 'calendar'] as ViewKind[]).map((k) => ({ value: k, label: t(`lists.kinds.${k}`) }))} />
            </Form.Item>
          </Col>
        </Row>
        <Space wrap size={16} style={{ marginBottom: 12 }}>
          <Checkbox checked={v.personal} disabled={!list.rights.manage} onChange={(e) => set({ personal: e.target.checked, isDefault: e.target.checked ? false : v.isDefault })}>{t('lists.views.personal')}</Checkbox>
          {!v.personal && <Checkbox checked={v.isDefault} onChange={(e) => set({ isDefault: e.target.checked })}>{t('lists.views.default')}</Checkbox>}
        </Space>
        {v.kind === 'board' && (
          <Form.Item label={t('lists.views.boardColumn')} required>
            <Select value={v.boardColumn ?? undefined} onChange={(x) => set({ boardColumn: x })} options={choiceColumns} />
          </Form.Item>
        )}
        {v.kind === 'calendar' && (
          <Row gutter={12}>
            <Col span={12}>
              <Form.Item label={t('lists.views.calendarStart')} required>
                <Select value={v.calendarStart ?? undefined} onChange={(x) => set({ calendarStart: x })} options={dateColumns} />
              </Form.Item>
            </Col>
            <Col span={12}>
              <Form.Item label={t('lists.views.calendarEnd')}>
                <Select allowClear value={v.calendarEnd ?? undefined} onChange={(x) => set({ calendarEnd: x ?? null })} options={dateColumns} />
              </Form.Item>
            </Col>
          </Row>
        )}
        <Form.Item label={t('lists.views.columns')} required>
          <Select mode="multiple" value={v.columns} onChange={(x) => set({ columns: x })} options={fields} />
        </Form.Item>
        {(v.kind === 'gallery' || v.kind === 'board') && (
          <Form.Item label={t('lists.views.cardFields')}>
            <Space wrap>
              {v.kind === 'gallery' && (
                <Select allowClear style={{ width: 200 }} placeholder={t('lists.views.cardImage')} value={v.card?.image} onChange={(x) => set({ card: { ...(v.card ?? {}), image: x } })}
                  options={columns.filter((c) => c.type === 'image').map((c) => ({ value: c.key, label: c.name }))} />
              )}
              <Select mode="multiple" style={{ minWidth: 300 }} maxCount={8} value={v.card?.fields ?? []} onChange={(x) => set({ card: { ...(v.card ?? {}), fields: x } })} options={fields} />
            </Space>
          </Form.Item>
        )}
        <Row gutter={12}>
          <Col xs={24} md={12}>
            <Form.Item label={t('lists.views.sortBy')}>
              <Space.Compact style={{ width: '100%' }}>
                <Select allowClear style={{ width: '70%' }} value={v.sortBy ?? undefined} onChange={(x) => set({ sortBy: x ?? null, sortBy2: x ? v.sortBy2 : null })} options={fields} />
                <Select style={{ width: '30%' }} value={v.sortDescending} onChange={(x) => set({ sortDescending: x })} options={[{ value: false, label: '↑' }, { value: true, label: '↓' }]} aria-label={t('lists.views.direction')} />
              </Space.Compact>
            </Form.Item>
            <Form.Item label={t('lists.views.thenSortBy')}>
              <Space.Compact style={{ width: '100%' }}>
                <Select allowClear style={{ width: '70%' }} disabled={!v.sortBy} value={v.sortBy2 ?? undefined} onChange={(x) => set({ sortBy2: x ?? null })}
                  options={fields.filter((f) => f.value !== v.sortBy)} aria-label={t('lists.views.thenSortBy')} />
                <Select style={{ width: '30%' }} disabled={!v.sortBy2} value={v.sortDescending2 ?? false} onChange={(x) => set({ sortDescending2: x })}
                  options={[{ value: false, label: '↑' }, { value: true, label: '↓' }]} aria-label={t('lists.views.direction2')} />
              </Space.Compact>
            </Form.Item>
          </Col>
          {v.kind !== 'board' && v.kind !== 'calendar' && (
            <Col xs={24} md={12}>
              <Form.Item label={t('lists.views.groupBy')}>
                <Space.Compact style={{ width: '100%' }}>
                  <Select allowClear style={{ width: '50%' }} value={v.groupBy ?? undefined} onChange={(x) => set({ groupBy: x ?? null, groupBy2: x ? v.groupBy2 : null })} options={fields} />
                  <Select allowClear style={{ width: '50%' }} disabled={!v.groupBy} placeholder={t('lists.views.thenBy')} value={v.groupBy2 ?? undefined} onChange={(x) => set({ groupBy2: x ?? null })} options={fields} />
                </Space.Compact>
              </Form.Item>
            </Col>
          )}
        </Row>
        <Form.Item label={t('lists.views.filters')}>
          <FilterRows value={v.filters} onChange={(filters) => set({ filters })} columns={columns} />
        </Form.Item>
        {(v.kind === 'list' || v.kind === 'compact') && (
          <>
            <Form.Item label={t('lists.views.totals')}>
              <Space wrap>
                {v.columns.map((k) => (
                  <Select key={k} allowClear style={{ width: 200 }} placeholder={fields.find((f) => f.value === k)?.label} value={v.totals?.[k]}
                    onChange={(fn) => {
                      const totals = { ...(v.totals ?? {}) }
                      if (fn) totals[k] = fn
                      else delete totals[k]
                      set({ totals })
                    }}
                    options={(['count', 'sum', 'avg', 'min', 'max'] as const).map((fn) => ({ value: fn, label: `${fields.find((f) => f.value === k)?.label}: ${t(`lists.totals.${fn}`)}` }))} />
                ))}
              </Space>
            </Form.Item>
            <Form.Item label={t('lists.views.rowFormat')} extra={t('lists.views.rowFormatHint')}>
              <Space orientation="vertical" style={{ width: '100%' }}>
                {rows.map((r, i) => (
                  <Space key={i} wrap>
                    <Select style={{ width: 170 }} value={r.column} onChange={(x) => set({ format: { rows: rows.map((y, j) => (j === i ? { ...y, column: x } : y)) } })} options={fields} aria-label={t('lists.views.column')} />
                    <Select style={{ width: 150 }} value={r.op} onChange={(x) => set({ format: { rows: rows.map((y, j) => (j === i ? { ...y, op: x } : y)) } })}
                      options={[...OPS, 'overdue' as const].map((o) => ({ value: o, label: t(`lists.ops.${o}`) }))} aria-label={t('lists.views.operator')} />
                    {!['empty', 'notempty', 'overdue'].includes(r.op) && (
                      <Input style={{ width: 140 }} value={r.value == null ? '' : String(r.value)} onChange={(e) => set({ format: { rows: rows.map((y, j) => (j === i ? { ...y, value: e.target.value } : y)) } })} aria-label={t('lists.views.value')} />
                    )}
                    <ColorSelect label={t('lists.columns.color')} value={r.color} onChange={(x) => set({ format: { rows: rows.map((y, j) => (j === i ? { ...y, color: x ?? 'blue-soft' } : y)) } })} />
                    <Button type="text" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} onClick={() => set({ format: { rows: rows.filter((_, j) => j !== i) } })} />
                  </Space>
                ))}
                <Button icon={<PlusOutlined />} onClick={() => set({ format: { rows: [...rows, { column: 'title', op: 'notempty', color: 'yellow-soft' }] } })}>{t('lists.views.addRule')}</Button>
              </Space>
            </Form.Item>
          </>
        )}
      </Form>
    </Modal>
  )
}

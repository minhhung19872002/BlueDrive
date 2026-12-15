import type { TFunction } from 'i18next'
import { Fragment, useState, type ClipboardEvent, type KeyboardEvent, type ReactNode } from 'react'
import { App, Button, Checkbox, Space, Tag, Tooltip, Typography } from 'antd'
import { CheckOutlined, EnvironmentOutlined, LockOutlined, PaperClipOutlined, RollbackOutlined, VerticalAlignBottomOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import type { ItemsPage, ListColumn, ListItem, ListView } from '@/api/lists'
import { COLOR_TOKENS, displayValue, fieldName, lookupExtras, mapUrl, parseClipboard, rawValue, rowColor } from './listDisplay'
import FieldInput, { type FieldEnv } from './FieldInput'

type Cell = { id: string; key: string }
type Staged = Record<string, Record<string, unknown>>

/** A text cell of the grid turned into a value of its column (paste from Excel). */
function fromText(column: ListColumn, text: string): unknown {
  const s = text.trim()
  if (s === '') return null
  switch (column.type) {
    case 'number':
    case 'currency':
    case 'rating': {
      const n = Number(s.replace(/\s/g, '').replace(/,(?=\d{3}\b)/g, ''))
      return Number.isFinite(n) ? n : s
    }
    case 'boolean':
      return /^(true|yes|có|co|x|1)$/i.test(s)
    case 'multi_choice':
    case 'tags':
      return s.split(/[;,]/).map((x) => x.trim()).filter(Boolean)
    case 'date_time': {
      const d = new Date(s)
      return Number.isNaN(d.getTime()) ? s : d.toISOString()
    }
    default:
      return s
  }
}

const pasteable = (c: ListColumn) => !['calculated', 'person', 'lookup', 'image', 'term', 'catalog'].includes(c.type)

function ValueCell({ column, item, page, t }: { column: ListColumn | undefined; item: ListItem; page: ItemsPage; t: TFunction }) {
  const key = column?.key
  const text = column ? displayValue(column, column.key, item, page, t) : ''
  if (!column || !key) return <>{text}</>
  const raw = rawValue(item, key)
  const colors = column.format?.choiceColors
  if (colors && (column.type === 'choice' || column.type === 'multi_choice') && raw != null) {
    const values = Array.isArray(raw) ? (raw as string[]) : [String(raw)]
    return (
      <Space size={4} wrap>
        {values.map((v) => {
          const c = COLOR_TOKENS[colors[v] ?? '']
          return <Tag key={v} style={c ? { background: c.bg, color: c.fg, borderColor: c.bg } : undefined}>{v}</Tag>
        })}
      </Space>
    )
  }
  if (column.format?.dataBar && typeof raw === 'number') {
    const pct = Math.max(0, Math.min(100, (raw / column.format.dataBar.max) * 100))
    const c = COLOR_TOKENS[column.format.dataBar.color] ?? COLOR_TOKENS.blue
    return (
      <div className="bs-databar" aria-label={text}>
        <div style={{ width: `${pct}%`, background: c.bg }} />
        <span>{text}</span>
      </div>
    )
  }
  if (column.type === 'link' && typeof raw === 'string') return <a href={raw} target="_blank" rel="noopener noreferrer">{raw}</a>
  if (column.type === 'location' && typeof raw === 'string' && raw)
    return (
      <a href={mapUrl(raw)} target="_blank" rel="noopener noreferrer" title={t('lists.location.map')}>
        <EnvironmentOutlined aria-hidden /> {raw}
      </a>
    )
  const extras = column.type === 'lookup' ? lookupExtras(column, item, page) : []
  return (
    <>
      {text}
      {extras.map((e) => <Typography.Text key={e.key} type="secondary" style={{ display: 'block', fontSize: 12 }}>{e.value}</Typography.Text>)}
    </>
  )
}

/**
 * The list and compact views (spec 6.4.3, 6.4.4): groups, totals, row formatting, and "Sửa trong lưới" — cells edited in place, pasting
 * a block from Excel, filling down, undo, all saved at once (bulk endpoint: all or nothing).
 */
export default function ListGrid({ view, columns, page, items, compact, gridMode, selected, onSelect, onOpen, onSaveGrid, saving, env }: {
  view: ListView | undefined
  columns: ListColumn[]
  page: ItemsPage
  items: ListItem[]
  compact: boolean
  gridMode: boolean
  selected: string[]
  onSelect: (ids: string[]) => void
  onOpen: (id: string) => void
  onSaveGrid: (changes: { id: string; values: Record<string, unknown> }[]) => Promise<void>
  saving: boolean
  env: FieldEnv
}) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const [staged, setStaged] = useState<Staged>({})
  const [undo, setUndo] = useState<Staged[]>([])
  const [active, setActive] = useState<Cell | null>(null)
  const keys = (view?.columns.length ? view.columns : ['title']).filter((k) => columns.some((c) => c.key === k) || ['id', 'createdAt', 'createdBy', 'updatedAt', 'updatedBy', 'approval'].includes(k))
  const byKey = Object.fromEntries(columns.map((c) => [c.key, c]))
  const value = (item: ListItem, key: string) => (staged[item.id] && key in staged[item.id] ? staged[item.id][key] : rawValue(item, key))
  const stage = (changes: Staged) => {
    setUndo((u) => [...u.slice(-49), staged])
    setStaged((s) => {
      const next = { ...s }
      for (const [id, v] of Object.entries(changes)) next[id] = { ...(next[id] ?? {}), ...v }
      return next
    })
  }
  const editableItem = (item: ListItem) => gridMode && item.canEdit
  const onPaste = (e: ClipboardEvent) => {
    if (!active || !gridMode) return
    const block = parseClipboard(e.clipboardData.getData('text/plain'))
    if (block.length === 0 || (block.length === 1 && block[0].length === 1)) return // a single cell pastes into the input itself
    e.preventDefault()
    const rowStart = items.findIndex((i) => i.id === active.id)
    const colStart = keys.indexOf(active.key)
    const changes: Staged = {}
    block.forEach((cells, r) => {
      const item = items[rowStart + r]
      if (!item || !item.canEdit) return
      cells.forEach((text, c) => {
        const column = byKey[keys[colStart + c]]
        if (column && pasteable(column)) changes[item.id] = { ...(changes[item.id] ?? {}), [column.key]: fromText(column, text) }
      })
    })
    stage(changes)
    message.info(t('lists.grid.pasted', { count: Object.keys(changes).length }))
  }
  const fillDown = () => {
    if (!active) return
    const source = items.find((i) => i.id === active.id)
    if (!source) return
    const v = value(source, active.key)
    const from = items.indexOf(source)
    const targets = selected.length > 0 ? items.filter((i) => selected.includes(i.id) && i.id !== source.id) : items.slice(from + 1)
    stage(Object.fromEntries(targets.filter((i) => i.canEdit).map((i) => [i.id, { [active.key]: v }])))
  }
  const onKeyDown = (e: KeyboardEvent) => {
    if (!gridMode) return
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'z' && undo.length > 0) {
      e.preventDefault()
      setStaged(undo[undo.length - 1])
      setUndo((u) => u.slice(0, -1))
    }
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'd') {
      e.preventDefault()
      fillDown()
    }
  }
  const changes = Object.entries(staged).map(([id, values]) => ({ id, values }))
  const save = async () => {
    await onSaveGrid(changes)
    setStaged({})
    setUndo([])
  }

  // Group header rows: items come sorted by group; a header shows where the value changes (counts from the server, over every item).
  const groupKey = view?.groupBy ?? null
  const groupCount = (v: unknown) => page.groups?.find((g) => (g.value ?? null) === (v == null ? null : String(v)))?.count
  const rows: ReactNode[] = []
  let lastGroup: unknown = Symbol('none')
  for (const item of items) {
    if (groupKey) {
      const g = rawValue(item, groupKey)
      const gv = g == null ? null : String(g)
      if (gv !== lastGroup) {
        lastGroup = gv
        const label = gv == null ? t('lists.grid.blank') : displayValue(byKey[groupKey], groupKey, item, page, t) || gv
        rows.push(
          <tr key={`g-${gv}`} className="bs-group-row">
            <td colSpan={keys.length + 2}>
              <b>{fieldName(groupKey, columns, t)}: {label}</b> <Typography.Text type="secondary">({groupCount(gv) ?? '…'}{page.groupsAreLowerBounds ? '+' : ''})</Typography.Text>
            </td>
          </tr>,
        )
      }
    }
    const color = rowColor(view, item)
    const tone = color ? COLOR_TOKENS[color.endsWith('-soft') ? color : `${color}-soft`] : undefined
    rows.push(
      <tr key={item.id} style={tone ? { background: tone.bg, color: tone.fg } : undefined} className={selected.includes(item.id) ? 'bs-row-selected' : undefined}>
        <td className="bs-cell-check">
          <Checkbox checked={selected.includes(item.id)} onChange={(e) => onSelect(e.target.checked ? [...selected, item.id] : selected.filter((x) => x !== item.id))} aria-label={t('lists.grid.select')} />
        </td>
        {keys.map((k, ci) => {
          const column = byKey[k]
          const isActive = active?.id === item.id && active.key === k
          const dirty = staged[item.id] && k in staged[item.id]
          const canEdit = editableItem(item) && column && column.type !== 'calculated'
          return (
            <td
              key={k}
              className={`${dirty ? 'bs-cell-dirty' : ''} ${isActive ? 'bs-cell-active' : ''}`}
              onClick={() => (gridMode ? setActive({ id: item.id, key: k }) : ci === 0 && onOpen(item.id))}
            >
              {canEdit && isActive ? (
                <FieldInput column={column} value={value(item, k)} onChange={(v) => stage({ [item.id]: { [k]: v } })} env={{ ...env, people: page.people, lookups: page.lookups }} autoFocus />
              ) : ci === 0 && !gridMode ? (
                <Button type="link" style={{ padding: 0, height: 'auto', textAlign: 'start', whiteSpace: 'normal' }} onClick={() => onOpen(item.id)}>
                  <ValueCell column={column} item={dirty ? { ...item, values: { ...item.values, ...staged[item.id] } } : item} page={page} t={t} />
                </Button>
              ) : (
                <ValueCell column={column} item={dirty ? { ...item, values: { ...item.values, ...staged[item.id] } } : item} page={page} t={t} />
              )}
            </td>
          )
        })}
        <td className="bs-cell-meta">
          {item.attachments > 0 && <Tooltip title={t('lists.item.attachments')}><PaperClipOutlined /></Tooltip>}
          {item.hasUniquePermissions && <Tooltip title={t('lists.grid.uniquePermissions')}><LockOutlined /></Tooltip>}
          {item.approvalStatus !== 'approved' && <Tag>{t(`lists.approval.${item.approvalStatus}`)}</Tag>}
        </td>
      </tr>,
    )
  }
  const totals = page.totals ?? null
  return (
    <div onPaste={onPaste} onKeyDown={onKeyDown}>
      {gridMode && (
        <Space wrap style={{ marginBottom: 8 }}>
          <Button type="primary" icon={<CheckOutlined />} disabled={changes.length === 0} loading={saving} onClick={() => void save()}>
            {t('lists.grid.save', { count: changes.length })}
          </Button>
          <Button icon={<RollbackOutlined />} disabled={undo.length === 0} onClick={() => { setStaged(undo[undo.length - 1]); setUndo((u) => u.slice(0, -1)) }}>
            {t('lists.grid.undo')}
          </Button>
          <Button icon={<VerticalAlignBottomOutlined />} disabled={!active} onClick={fillDown}>
            {t('lists.grid.fillDown')}
          </Button>
          <Typography.Text type="secondary">{t('lists.grid.hint')}</Typography.Text>
        </Space>
      )}
      <div className="bs-grid-wrap">
        <table className={`bs-grid ${compact ? 'bs-grid-compact' : ''}`}>
          <thead>
            <tr>
              <th className="bs-cell-check">
                <Checkbox
                  checked={items.length > 0 && selected.length === items.length}
                  indeterminate={selected.length > 0 && selected.length < items.length}
                  onChange={(e) => onSelect(e.target.checked ? items.map((i) => i.id) : [])}
                  aria-label={t('lists.grid.selectAll')}
                />
              </th>
              {keys.map((k) => <th key={k} scope="col">{fieldName(k, columns, t)}</th>)}
              <th aria-label={t('lists.grid.state')} />
            </tr>
          </thead>
          <tbody>
            {rows.length > 0 ? rows : (
              <tr><td colSpan={keys.length + 2} className="bs-grid-empty">{t('lists.empty')}</td></tr>
            )}
          </tbody>
          {totals && (
            <tfoot>
              <tr>
                <td />
                {keys.map((k) => (
                  <td key={k}>
                    {totals[k] != null && (
                      <Fragment>
                        <Typography.Text type="secondary">{t(`lists.totals.${view?.totals?.[k] ?? 'count'}`)}: </Typography.Text>
                        <b>{new Intl.NumberFormat(undefined, { maximumFractionDigits: 2 }).format(totals[k] as number)}</b>
                      </Fragment>
                    )}
                  </td>
                ))}
                <td />
              </tr>
            </tfoot>
          )}
        </table>
      </div>
    </div>
  )
}

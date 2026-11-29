import { useState, type DragEvent } from 'react'
import { Button, Card, Empty, Select, Space, Spin, Typography } from 'antd'
import { LeftOutlined, RightOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import dayjs, { type Dayjs } from 'dayjs'
import { queryItems, updateItem, type ItemsPage, type ListColumn, type ListFilter, type ListItem, type ListView } from '@/api/lists'
import { useApiMutation } from '@/hooks/useApiMutation'
import { COLOR_TOKENS, displayValue, fieldName, itemTitle } from './listDisplay'
import { ImageThumb } from './FieldInput'

interface Common {
  listId: string
  view: ListView
  columns: ListColumn[]
  filters: ListFilter[]
  search: string
  onOpen: (id: string) => void
}

function CardFields({ item, page, view, columns }: { item: ListItem; page: ItemsPage; view: ListView; columns: ListColumn[] }) {
  const { t } = useTranslation()
  const fields = view.card?.fields?.length ? view.card.fields : view.columns.filter((k) => k !== 'title').slice(0, 3)
  return (
    <dl className="bs-card-fields">
      {fields.map((k) => {
        const text = displayValue(columns.find((c) => c.key === k), k, item, page, t)
        return text ? (
          <div key={k}>
            <dt>{fieldName(k, columns, t)}</dt>
            <dd>{text}</dd>
          </div>
        ) : null
      })}
    </dl>
  )
}

/** One lane of the board: its own query (a filter on the lane's value), so a lane of a big list loads on its own. */
function Lane({ common, column, value, dragging, onDragStart, onDrop, moveTo }: {
  common: Common
  column: ListColumn
  value: string | null
  dragging: string | null
  onDragStart: (id: string) => void
  onDrop: (value: string | null) => void
  moveTo: (id: string, value: string | null) => void
}) {
  const { t } = useTranslation()
  const [over, setOver] = useState(false)
  const filter: ListFilter = value === null ? { column: column.key, op: 'empty' } : { column: column.key, op: 'eq', value }
  const q = useQuery({
    queryKey: ['lists', common.listId, 'items', 'lane', common.view.id, value, common.filters, common.search],
    queryFn: () => queryItems(common.listId, { viewId: common.view.id, filters: [...common.filters, filter], search: common.search || null, pageSize: 100, noGroups: true }),
  })
  const color = value ? COLOR_TOKENS[column.format?.choiceColors?.[value] ?? ''] : undefined
  const lanes = [...column.choices, null]
  return (
    <section
      className={`bs-lane ${over ? 'bs-lane-over' : ''}`}
      aria-label={value ?? t('lists.grid.blank')}
      onDragOver={(e: DragEvent) => {
        if (dragging) {
          e.preventDefault()
          setOver(true)
        }
      }}
      onDragLeave={() => setOver(false)}
      onDrop={(e) => {
        e.preventDefault()
        setOver(false)
        onDrop(value)
      }}
    >
      <header className="bs-lane-head" style={color ? { borderTopColor: color.bg } : undefined}>
        <b>{value ?? t('lists.grid.blank')}</b> <Typography.Text type="secondary">{q.data ? `${q.data.total}${q.data.totalIsLowerBound ? '+' : ''}` : ''}</Typography.Text>
      </header>
      {q.isLoading && <Spin />}
      {(q.data?.items ?? []).map((item) => (
        <Card
          key={item.id}
          size="small"
          className="bs-board-card"
          draggable={item.canEdit}
          onDragStart={() => onDragStart(item.id)}
          title={<Button type="link" style={{ padding: 0 }} onClick={() => common.onOpen(item.id)}>{itemTitle(item)}</Button>}
          extra={item.canEdit && (
            <Select
              size="small"
              variant="borderless"
              value={value ?? '__blank'}
              aria-label={t('lists.board.moveTo')}
              popupMatchSelectWidth={false}
              onChange={(v) => moveTo(item.id, v === '__blank' ? null : v)}
              options={lanes.map((l) => ({ value: l ?? '__blank', label: l ?? t('lists.grid.blank') }))}
            />
          )}
        >
          {q.data && <CardFields item={item} page={q.data} view={common.view} columns={common.columns} />}
        </Card>
      ))}
    </section>
  )
}

/** Board (Kanban, spec 6.4.3): lanes are the choices of the board column; drag a card, or use its "move to" menu (keyboard). */
export function BoardView(common: Common) {
  const qc = useQueryClient()
  const column = common.columns.find((c) => c.key === common.view.boardColumn)
  const [dragging, setDragging] = useState<string | null>(null)
  const move = useApiMutation(({ id, value }: { id: string; value: string | null }) => updateItem(id, { [column!.key]: value }), {
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['lists', common.listId, 'items'] }),
  })
  if (!column) return <Empty />
  const lanes = [...column.choices, null]
  return (
    <div className="bs-board">
      {lanes.map((v) => (
        <Lane
          key={v ?? '__blank'}
          common={common}
          column={column}
          value={v}
          dragging={dragging}
          onDragStart={setDragging}
          onDrop={(value) => {
            if (dragging) move.mutate({ id: dragging, value })
            setDragging(null)
          }}
          moveTo={(id, value) => move.mutate({ id, value })}
        />
      ))}
    </div>
  )
}

/** Calendar (spec 6.4.3): a month; items from their start to their end date (one day without an end column). */
export function CalendarView(common: Common) {
  const { t } = useTranslation()
  const [month, setMonth] = useState<Dayjs>(() => dayjs().startOf('month'))
  const start = common.view.calendarStart!
  const end = common.view.calendarEnd ?? null
  const from = month.startOf('month').startOf('week')
  const to = month.endOf('month').endOf('week').add(1, 'day').startOf('day')
  const range: ListFilter[] = end
    ? [{ column: start, op: 'lt', value: to.toISOString() }, { column: end, op: 'ge', value: from.toISOString() }]
    : [{ column: start, op: 'ge', value: from.toISOString() }, { column: start, op: 'lt', value: to.toISOString() }]
  const q = useQuery({
    queryKey: ['lists', common.listId, 'items', 'calendar', common.view.id, from.toISOString(), common.filters, common.search],
    queryFn: () => queryItems(common.listId, { viewId: common.view.id, filters: [...common.filters, ...range], search: common.search || null, pageSize: 500, sortBy: start, noGroups: true }),
  })
  const days: Dayjs[] = []
  for (let d = from; d.isBefore(to); d = d.add(1, 'day')) days.push(d)
  const on = (day: Dayjs) =>
    (q.data?.items ?? []).filter((i) => {
      const s = i.values[start] ? dayjs(String(i.values[start])) : null
      if (!s) return false
      const e = end && i.values[end] ? dayjs(String(i.values[end])) : s
      return !day.isBefore(s.startOf('day')) && !day.isAfter(e.endOf('day'))
    })
  return (
    <div className="bs-calendar">
      <Space style={{ marginBottom: 8 }}>
        <Button icon={<LeftOutlined />} aria-label={t('lists.calendar.previous')} onClick={() => setMonth(month.subtract(1, 'month'))} />
        <Typography.Title level={5} style={{ margin: 0, minWidth: 160, textAlign: 'center' }}>{month.format('MMMM YYYY')}</Typography.Title>
        <Button icon={<RightOutlined />} aria-label={t('lists.calendar.next')} onClick={() => setMonth(month.add(1, 'month'))} />
        <Button onClick={() => setMonth(dayjs().startOf('month'))}>{t('lists.calendar.today')}</Button>
        {q.isFetching && <Spin size="small" />}
      </Space>
      <div className="bs-calendar-grid" role="grid" aria-label={month.format('MMMM YYYY')}>
        {days.slice(0, 7).map((d) => <div key={`h${d.day()}`} className="bs-calendar-head" role="columnheader">{d.format('ddd')}</div>)}
        {days.map((d) => (
          <div key={d.toISOString()} role="gridcell" className={`bs-calendar-day ${d.month() !== month.month() ? 'bs-calendar-out' : ''} ${d.isSame(dayjs(), 'day') ? 'bs-calendar-today' : ''}`}>
            <span className="bs-calendar-num">{d.date()}</span>
            {on(d).slice(0, 4).map((i) => (
              <button key={i.id} type="button" className="bs-calendar-item" onClick={() => common.onOpen(i.id)}>{itemTitle(i)}</button>
            ))}
            {on(d).length > 4 && <Typography.Text type="secondary" style={{ fontSize: 12 }}>{t('lists.calendar.more', { count: on(d).length - 4 })}</Typography.Text>}
          </div>
        ))}
      </div>
    </div>
  )
}

/** Gallery (cards, spec 6.4.3): the card's image column and fields. */
export function GalleryView({ items, page, view, columns, onOpen }: { items: ListItem[]; page: ItemsPage; view: ListView; columns: ListColumn[]; onOpen: (id: string) => void }) {
  const { t } = useTranslation()
  const image = view.card?.image ?? columns.find((c) => c.type === 'image')?.key
  if (items.length === 0) return <Empty description={t('lists.empty')} />
  return (
    <div className="bs-gallery-cards">
      {items.map((item) => (
        <Card
          key={item.id}
          hoverable
          size="small"
          onClick={() => onOpen(item.id)}
          cover={image && typeof item.values[image] === 'string' ? <ImageThumb fileId={String(item.values[image])} width="100%" height={140} /> : undefined}
        >
          <Card.Meta title={itemTitle(item)} description={<CardFields item={item} page={page} view={view} columns={columns} />} />
        </Card>
      ))}
    </div>
  )
}

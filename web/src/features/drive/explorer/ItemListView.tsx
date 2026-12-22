import { useState } from 'react'
import { Button, Checkbox, Dropdown, Table, Tag, Tooltip, Typography, type TableProps } from 'antd'
import { CaretDownOutlined, CaretRightOutlined, CheckOutlined, DownloadOutlined, LockOutlined, MoreOutlined, ShareAltOutlined, StarFilled, TableOutlined } from '@ant-design/icons'
import type { SorterResult, SortOrder } from 'antd/es/table/interface'
import type { Breakpoint } from 'antd/es/_util/responsiveObserver'
import { useTranslation } from 'react-i18next'
import type { DriveItem } from '@/types/drive'
import { formatBytes, formatDateTime } from '@/utils/format'
import FileTypeIcon from '../components/FileTypeIcon'
import ShortcutTag from '../components/ShortcutTag'
import { APPROVAL_COLORS, itemKey } from '../utils'
import type { ItemViewProps } from './types'
import FitDropdown from '../components/FitDropdown'
import { LIST_COLUMNS, useListColumns, type ListColumn } from '@/stores/listColumns'
import { GROUP_BYS, type ItemGroup } from './grouping'

interface ItemListViewProps extends ItemViewProps {
  sort: string | undefined
  onSortChange: (sort: string | undefined) => void
  /** The info panel takes room next to the list: show fewer columns before scrolling. */
  infoOpen?: boolean
  /** Compact list (OD-155): lower rows and small icons, more items on screen. */
  compact?: boolean
  /** Group by (OD-159): the items split into groups, or null. */
  groups?: ItemGroup[] | null
}

/** A group's heading row in the table (OD-159); the items of a collapsed group are left out. */
interface GroupRow {
  group: ItemGroup
}
type Row = DriveItem | GroupRow
const isGroup = (row: Row): row is GroupRow => 'group' in row
const rowKey = (row: Row) => (isGroup(row) ? `group:${row.group.key}` : itemKey(row))

const SORTABLE = ['name', 'size', 'updatedAt']

/** Quick actions shown next to the name while the row is hovered (only those the item's menu offers). */
const QUICK_ACTIONS = [
  { key: 'share', icon: <ShareAltOutlined />, label: 'actions.share' },
  { key: 'download', icon: <DownloadOutlined />, label: 'actions.download' },
] as const

/** Clicks on these elements must not change the selection (checkbox cell, action buttons). */
const IGNORE_CLICK = '.ant-table-selection-column, .ant-checkbox-wrapper, button, a, .bd-row-actions'

/** Explorer list view: antd Table with server sorting by name / size / updatedAt. */
export default function ItemListView(props: ItemListViewProps) {
  const { items, loading, selected, dropTarget, isMobile, sort, onSortChange, empty, compact } = props
  const { t } = useTranslation()
  const order = (key: string): SortOrder => (sort === key ? 'ascend' : sort === `-${key}` ? 'descend' : null)
  const shown = useListColumns((s) => s.shown)
  const toggleColumn = useListColumns((s) => s.toggle)
  const resetColumns = useListColumns((s) => s.reset)
  const groupBy = useListColumns((s) => s.groupBy)
  const setGroupBy = useListColumns((s) => s.setGroupBy)
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set())
  const toggleGroup = (key: string) =>
    setCollapsed((now) => {
      const next = new Set(now)
      if (!next.delete(key)) next.add(key)
      return next
    })
  const groups = props.groups ?? null
  const rows: Row[] = groups
    ? groups.flatMap((g) => [{ group: g } as Row, ...(collapsed.has(g.key) ? [] : g.items)])
    : items
  // Phones keep the fixed short set (modified date only).
  const has = (c: ListColumn) => (isMobile ? c === 'updatedAt' : shown.includes(c))
  const columnLabel: Record<ListColumn, string> = {
    owner: t('drive.colOwner'),
    updatedAt: t('drive.colModified'),
    createdAt: t('drive.colCreated'),
    size: t('drive.colSize'),
    type: t('drive.colType'),
    tags: t('drive.colTags'),
  }

  const columns: TableProps<DriveItem>['columns'] = [
    {
      title: t('drive.colName'),
      key: 'name',
      sorter: true,
      sortOrder: order('name'),
      ellipsis: true,
      render: (_, item) => {
        const menu = props.rowMenu(item)
        const offered = new Set((menu.items ?? []).map((m) => (m && 'key' in m ? String(m.key) : '')))
        return (
          <div className="bd-name-cell">
            <FileTypeIcon type={item.type} mediaType={item.mediaType} extension={item.extension} isDocumentSet={item.isDocumentSet} size={compact ? 16 : 24} />
            <Typography.Text ellipsis className="bd-item-name" title={item.name}>
              {item.name}
            </Typography.Text>
            <ShortcutTag item={item} />
            {item.checkedOutBy && (
              <Tooltip title={t('library.checkedOutTag')}>
                <LockOutlined style={{ color: '#fa8c16', flex: 'none' }} aria-label={t('library.checkedOutTag')} />
              </Tooltip>
            )}
            {item.isStarred && <StarFilled style={{ color: '#faad14', flex: 'none' }} />}
            {item.approvalStatus && item.approvalStatus !== 'approved' && (
              <Tag color={APPROVAL_COLORS[item.approvalStatus]} style={{ flex: 'none', marginInlineEnd: 0 }}>
                {t(`approval.status.${item.approvalStatus}`)}
              </Tag>
            )}
            {!isMobile && (
              <span className="bd-row-actions bd-quick-actions">
                <FitDropdown menu={menu} align="left">
                  <Button type="text" size="small" icon={<MoreOutlined />} aria-label={t('actions.more')} title={t('actions.more')} />
                </FitDropdown>
                {QUICK_ACTIONS.filter((a) => offered.has(a.key)).map((a) => (
                  <Button
                    key={a.key}
                    type="text"
                    size="small"
                    icon={a.icon}
                    aria-label={t(a.label)}
                    title={t(a.label)}
                    onClick={(e) => {
                      e.stopPropagation()
                      props.runAction(a.key, item)
                    }}
                  />
                ))}
              </span>
            )}
          </div>
        )
      },
    },
    ...(has('owner')
      ? [
          {
            title: t('drive.colOwner'),
            key: 'owner',
            width: 180,
            // Responsive: dropped on narrower windows (and earlier when the info panel, which shows the owner, is open).
            responsive: props.infoOpen ? (['xxl'] as Breakpoint[]) : (['xl'] as Breakpoint[]),
            ellipsis: true,
            render: (_: unknown, item: DriveItem) => item.createdByName ?? '—',
          },
        ]
      : []),
    ...(has('updatedAt')
      ? [
          {
            title: t('drive.colModified'),
            key: 'updatedAt',
            width: isMobile ? 120 : 160,
            sorter: true,
            sortOrder: order('updatedAt'),
            render: (_: unknown, item: DriveItem) => formatDateTime(item.updatedAt ?? item.createdAt),
          },
        ]
      : []),
    ...(has('createdAt')
      ? [
          {
            title: t('drive.colCreated'),
            key: 'createdAt',
            width: 160,
            render: (_: unknown, item: DriveItem) => formatDateTime(item.createdAt),
          },
        ]
      : []),
    ...(has('type')
      ? [
          {
            title: t('drive.colType'),
            key: 'type',
            width: 100,
            ellipsis: true,
            render: (_: unknown, item: DriveItem) => (item.type === 'folder' ? t('info.folder') : (item.extension ?? '').replace(/^\./, '').toUpperCase() || '—'),
          },
        ]
      : []),
    ...(has('tags')
      ? [
          {
            title: t('drive.colTags'),
            key: 'tags',
            width: 180,
            ellipsis: true,
            render: (_: unknown, item: DriveItem) => (item.tags?.length ? item.tags.join(', ') : ''),
          },
        ]
      : []),
    ...(has('size')
      ? [
          {
            title: t('drive.colSize'),
            key: 'size',
            width: 110,
            sorter: true,
            sortOrder: order('size'),
            align: 'right' as const,
            render: (_: unknown, item: DriveItem) => (item.type === 'folder' ? '—' : formatBytes(item.sizeBytes)),
          },
        ]
      : []),
    // OneDrive's "Show/hide columns" (OD-158) at the end of the header.
    ...(!isMobile
      ? [
          {
            key: 'columns',
            width: 48,
            title: (
              <Dropdown
                trigger={['click']}
                menu={{
                  items: [
                    ...LIST_COLUMNS.map((c) => ({
                      key: c,
                      label: columnLabel[c],
                      icon: shown.includes(c) ? <CheckOutlined /> : <span className="bd-menu-icon-space" />,
                    })),
                    { type: 'divider' as const },
                    {
                      key: 'groupBy',
                      label: t('drive.group.by'),
                      children: GROUP_BYS.map((g) => ({
                        key: `group:${g}`,
                        label: g === 'none' ? t('drive.group.none') : columnLabel[g === 'modified' ? 'updatedAt' : g],
                        icon: groupBy === g ? <CheckOutlined /> : <span className="bd-menu-icon-space" />,
                      })),
                    },
                    { type: 'divider' as const },
                    { key: 'reset', label: t('drive.columnsReset') },
                  ],
                  onClick: ({ key, domEvent }) => {
                    domEvent.stopPropagation()
                    if (key === 'reset') resetColumns()
                    else if (key.startsWith('group:')) setGroupBy(key.slice(6) as (typeof GROUP_BYS)[number])
                    else toggleColumn(key as ListColumn)
                  },
                }}
              >
                <Button type="text" size="small" icon={<TableOutlined />} aria-label={t('drive.columns')} title={t('drive.columns')} />
              </Dropdown>
            ),
          },
        ]
      : []),
    // Phones have no hover: they keep a trailing "..." column (desktop shows it next to the name on hover).
    ...(isMobile
      ? [
          {
            key: 'actions',
            width: 48,
            render: (_: unknown, item: DriveItem) => (
              <span className="bd-row-actions">
                <FitDropdown menu={props.rowMenu(item)}>
                  <Button type="text" size="small" icon={<MoreOutlined />} aria-label={t('common.actions')} />
                </FitDropdown>
              </span>
            ),
          },
        ]
      : []),
  ]

  // Group headings: the name cell shows the heading (a button that folds the group), the other cells stay empty.
  const tableColumns = (columns ?? []).map((col, index) => ({
    ...col,
    render: (value: unknown, row: Row, i: number) => {
      if (!isGroup(row)) return col.render ? col.render(value, row, i) : (value as React.ReactNode)
      if (index !== 0) return null
      const open = !collapsed.has(row.group.key)
      return (
        <Button
          type="text"
          size="small"
          className="bd-group-heading"
          icon={open ? <CaretDownOutlined /> : <CaretRightOutlined />}
          aria-expanded={open}
          onClick={() => toggleGroup(row.group.key)}
        >
          <span className="bd-group-label">{row.group.label}</span>
          <span className="bd-group-count">({row.group.items.length})</span>
        </Button>
      )
    },
  })) as TableProps<Row>['columns']

  return (
    <Table<Row>
      rowKey={rowKey}
      size={compact ? 'small' : 'middle'}
      className={compact ? 'bd-explorer-table bd-explorer-table-compact' : 'bd-explorer-table'}
      dataSource={rows}
      columns={tableColumns}
      loading={loading}
      pagination={false}
      locale={{ emptyText: empty }}
      rowSelection={{
        selectedRowKeys: [...selected],
        onChange: (keys) => props.onSelectionChange((keys as string[]).filter((k) => !k.startsWith('group:'))),
        columnWidth: 40,
        getCheckboxProps: (row) => (isGroup(row) ? { disabled: true } : {}),
        // A group's heading selects or clears all its items.
        renderCell: (_checked, row, _i, node) => {
          if (!isGroup(row)) return node
          const keys = row.group.items.map(itemKey)
          const count = keys.filter((k) => selected.has(k)).length
          return (
            <Checkbox
              checked={count > 0 && count === keys.length}
              indeterminate={count > 0 && count < keys.length}
              aria-label={t('drive.group.select', { name: row.group.label })}
              onChange={(e) => {
                const next = new Set(selected)
                for (const k of keys) {
                  if (e.target.checked) next.add(k)
                  else next.delete(k)
                }
                props.onSelectionChange([...next])
              }}
            />
          )
        },
      }}
      rowClassName={(row) => {
        if (isGroup(row)) return 'bd-group-row'
        const key = itemKey(row)
        return [selected.has(key) ? 'bd-row-selected' : '', dropTarget === key ? 'bd-drop-target' : ''].join(' ')
      }}
      onChange={(_p, _f, sorter) => {
        const s = (Array.isArray(sorter) ? sorter[0] : sorter) as SorterResult<Row>
        const key = String(s?.columnKey ?? '')
        onSortChange(s?.order && SORTABLE.includes(key) ? `${s.order === 'descend' ? '-' : ''}${key}` : undefined)
      }}
      onRow={(item) => isGroup(item) ? {} : ({
        ...props.dragProps(item),
        onClick: (e) => {
          // Clicks inside portaled menus bubble through React to the row: ignore them.
          if (!e.currentTarget.contains(e.target as Node) || (e.target as HTMLElement).closest(IGNORE_CLICK)) return
          props.onItemClick(item, e)
        },
        onContextMenu: (e) => props.onContextMenu(item, e),
      })}
      // Minimum width: only small windows scroll horizontally, the name column never gets squeezed.
      scroll={{ x: isMobile ? undefined : 600 }}
      // Header row and horizontal scrollbar stay on screen (below the app header, and below the selection command bar that
      // sticks while items are selected: 32px buttons + 2 × 8px padding; at the bottom of the window).
      sticky={isMobile ? undefined : { offsetHeader: selected.size > 0 ? 64 + 48 : 64 }}
    />
  )
}

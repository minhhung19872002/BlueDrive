import { Empty, Spin, theme } from 'antd'
import { createContext, Fragment, useContext, type CSSProperties, type KeyboardEvent, type ReactNode } from 'react'

/**
 * The list the screens use (rows with a title, a description, actions on the right), in place of AntD's `List`, which AntD 6
 * deprecates (its successor `Listy` is a virtual list without items, meta or footer). Same props as the part of `List` BlueDrive used,
 * so screens only change the import; colours, spacing and split lines come from the AntD theme tokens (site themes keep working).
 */
type Size = 'small' | 'default' | 'large'

/** Like AntD's List: the item's `key`, else its `id`, else its position. */
function rowKey(item: unknown, index: number): React.Key {
  if (item && typeof item === 'object') {
    const o = item as { key?: unknown; id?: unknown }
    if (typeof o.key === 'string' || typeof o.key === 'number') return o.key
    if (typeof o.id === 'string' || typeof o.id === 'number') return o.id
  }
  return index
}

const SizeContext = createContext<{ size: Size; split: boolean; inset: number }>({ size: 'default', split: true, inset: 0 })

export interface SimpleListProps<T> {
  dataSource?: readonly T[]
  renderItem: (item: T, index: number) => ReactNode
  size?: Size
  /** Lines between rows (default true). */
  split?: boolean
  /** A border around the list, rows indented from it. */
  bordered?: boolean
  header?: ReactNode
  footer?: ReactNode
  loading?: boolean
  locale?: { emptyText?: ReactNode }
  className?: string
  style?: CSSProperties
}

function SimpleList<T>({ dataSource, renderItem, size = 'default', split = true, bordered, header, footer, loading, locale, className, style }: SimpleListProps<T>) {
  const { token } = theme.useToken()
  const items = dataSource ?? []
  const pad = size === 'small' ? token.paddingXS : size === 'large' ? token.padding : token.paddingSM
  const inset = bordered ? (size === 'small' ? token.padding : token.paddingLG) : 0
  const edge = { padding: `${pad}px ${inset}px`, color: token.colorText }
  const body =
    items.length > 0 ? (
      <ul style={{ listStyle: 'none', margin: 0, padding: 0 }}>
        {items.map((item, i) => (
          <Fragment key={rowKey(item, i)}>{renderItem(item, i)}</Fragment>
        ))}
      </ul>
    ) : loading ? (
      <div style={{ minHeight: 48 }} />
    ) : (
      <div className="bd-list-empty-text" style={{ padding: token.padding, textAlign: 'center', color: token.colorTextDescription }}>
        {locale?.emptyText ?? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} />}
      </div>
    )
  return (
    <div
      className={['bd-list', className].filter(Boolean).join(' ')}
      style={bordered ? { border: `1px solid ${token.colorBorder}`, borderRadius: token.borderRadiusLG, ...style } : style}
    >
      {header != null && <div style={{ ...edge, borderBottom: split ? `1px solid ${token.colorSplit}` : undefined }}>{header}</div>}
      <SizeContext.Provider value={{ size, split, inset }}>
        <Spin spinning={!!loading}>{body}</Spin>
      </SizeContext.Provider>
      {footer != null && <div style={{ ...edge, borderTop: split && items.length > 0 ? `1px solid ${token.colorSplit}` : undefined }}>{footer}</div>}
    </div>
  )
}

export interface SimpleListItemProps {
  children?: ReactNode
  /** Shown on the right, separated like AntD's list actions. */
  actions?: ReactNode[]
  extra?: ReactNode
  className?: string
  style?: CSSProperties
  onClick?: () => void
}

function Item({ children, actions, extra, className, style, onClick }: SimpleListItemProps) {
  const { token } = theme.useToken()
  const { size, split, inset } = useContext(SizeContext)
  const pad = size === 'small' ? token.paddingXS : size === 'large' ? token.padding : token.paddingSM
  // A clickable row is reachable and usable by keyboard like a button.
  const clickable = onClick
    ? {
        role: 'button',
        tabIndex: 0,
        onClick,
        onKeyDown: (e: KeyboardEvent) => {
          if (e.target === e.currentTarget && (e.key === 'Enter' || e.key === ' ')) {
            e.preventDefault()
            onClick()
          }
        },
      }
    : {}
  const shown = (actions ?? []).filter((a) => a != null && a !== false)
  return (
    <li
      className={['bd-list-item', className].filter(Boolean).join(' ')}
      style={{
        display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: token.marginSM, padding: `${pad}px ${inset}px`,
        color: token.colorText, borderBottom: split ? `1px solid ${token.colorSplit}` : undefined, cursor: onClick ? 'pointer' : undefined, ...style,
      }}
      {...clickable}
    >
      <div style={{ flex: 1, minWidth: 0 }}>{children}</div>
      {shown.length > 0 && (
        <ul style={{ display: 'flex', alignItems: 'center', listStyle: 'none', margin: 0, padding: 0, flex: 'none' }}>
          {shown.map((a, i) => (
            <li key={i} style={{ padding: `0 ${token.paddingXS}px`, borderInlineStart: i > 0 ? `1px solid ${token.colorSplit}` : undefined, lineHeight: 1 }}>{a}</li>
          ))}
        </ul>
      )}
      {extra != null && <div style={{ flex: 'none' }}>{extra}</div>}
    </li>
  )
}

export interface SimpleListMetaProps {
  avatar?: ReactNode
  title?: ReactNode
  description?: ReactNode
}

function Meta({ avatar, title, description }: SimpleListMetaProps) {
  const { token } = theme.useToken()
  return (
    <div style={{ display: 'flex', alignItems: 'flex-start', gap: token.margin, minWidth: 0 }}>
      {avatar != null && <div style={{ flex: 'none' }}>{avatar}</div>}
      <div style={{ flex: 1, minWidth: 0 }}>
        {title != null && <div className="bd-list-item-meta-title" style={{ color: token.colorText, fontWeight: 500, marginBottom: description != null ? 4 : 0 }}>{title}</div>}
        {description != null && <div style={{ color: token.colorTextDescription }}>{description}</div>}
      </div>
    </div>
  )
}

Item.Meta = Meta
SimpleList.Item = Item

export default SimpleList

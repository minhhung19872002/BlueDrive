import { useMemo, type ReactNode } from 'react'
import { Button, Card, Carousel, Empty, Skeleton, Table, Typography } from 'antd'
import SimpleList from '@/components/SimpleList'
import { FileOutlined, FolderOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import hljs from 'highlight.js/lib/common'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { listItems } from '@/api/drive'
import { pageKeys, recentDocuments } from '@/api/pages'
import { getSiteContents, siteKeys } from '@/api/sites'
import { getItem, getList, listColumns, listKeys, queryItems } from '@/api/lists'
import { displayValue, fieldName, itemTitle } from '@/features/lists/listDisplay'
import { formatDateTime } from '@/utils/format'
import { useFileUrl, useWebPartEnv } from './context'
import { useListConsumer, useListSelection } from './listSelection'

type Props = Record<string, unknown>
const str = (v: unknown) => (typeof v === 'string' ? v : '')
const num = (v: unknown, d: number) => (typeof v === 'number' ? v : d)

/** Internal links stay in the app; others open safely in a new tab (already filtered on the server). */
function SmartLink({ href, children, className }: { href: string; children: ReactNode; className?: string }) {
  if (href.startsWith('/') || href.startsWith('#')) return <Link to={href} className={className}>{children}</Link>
  return (
    <a href={href} target="_blank" rel="noopener noreferrer" className={className}>
      {children}
    </a>
  )
}

export function TextView({ props }: { props: Props }) {
  // Sanitized on the server before saving and again before sending (spec 0.2.4); headings carry their anchors.
  return <div className="bs-rte" dangerouslySetInnerHTML={{ __html: str(props.html) }} />
}

export function MarkdownView({ props }: { props: Props }) {
  const html = str(props.html)
  return html ? <div className="bs-rte" dangerouslySetInnerHTML={{ __html: html }} /> : <pre className="bs-code">{str(props.source)}</pre>
}

export function CodeView({ props }: { props: Props }) {
  const code = str(props.code)
  const lang = str(props.language) || 'plaintext'
  const html = useMemo(() => {
    try {
      return lang === 'plaintext' ? null : hljs.highlight(code, { language: lang, ignoreIllegals: true }).value
    } catch {
      return null
    }
  }, [code, lang])
  const lines = props.lineNumbers === true ? code.split('\n').length : 0
  return (
    <pre className={`bs-code hljs ${props.wrap === true ? 'bs-code-wrap' : ''}`} aria-label={lang}>
      {lines > 0 && (
        <span className="bs-code-lines" aria-hidden>
          {Array.from({ length: lines }, (_, i) => i + 1).join('\n')}
        </span>
      )}
      {/* highlight.js escapes the code itself; nothing else is injected. */}
      {html ? <code dangerouslySetInnerHTML={{ __html: html }} /> : <code>{code}</code>}
    </pre>
  )
}

export function DividerView({ props }: { props: Props }) {
  return <hr className="bs-divider" style={{ width: `${num(props.width, 100)}%` }} />
}

export function SpacerView({ props }: { props: Props }) {
  return <div style={{ height: num(props.height, 40) }} aria-hidden />
}

export function TocView({ props }: { props: Props }) {
  const { headings } = useWebPartEnv()
  const { t } = useTranslation()
  const levels = num(props.levels, 2)
  const items = headings.filter((h) => h.level <= levels)
  return (
    <nav className="bs-toc" aria-label={str(props.title) || t('pages.webParts.toc')}>
      {str(props.title) && <Typography.Title level={5}>{str(props.title)}</Typography.Title>}
      {items.length === 0 ? (
        <Typography.Text type="secondary">{t('pages.toc.empty')}</Typography.Text>
      ) : (
        <ul>
          {items.map((h) => (
            <li key={h.id} style={{ marginInlineStart: (h.level - 1) * 16 }}>
              <a href={`#${h.id}`}>{h.text}</a>
            </li>
          ))}
        </ul>
      )}
    </nav>
  )
}

function bgClass(bg: unknown) {
  return bg === 'neutral' || bg === 'soft' || bg === 'strong' ? `bs-bg-${bg}` : ''
}

export function BannerView({ props }: { props: Props }) {
  const image = useFileUrl(str(props.imageFileId) || undefined)
  const overlay = num(props.overlay, 40) / 100
  return (
    <div
      className={`bs-banner ${image ? 'bs-banner-image' : bgClass(props.background ?? 'strong')}`}
      style={{
        textAlign: (str(props.alignment) || 'left') as 'left',
        backgroundImage: image ? `linear-gradient(rgba(0,0,0,${overlay}),rgba(0,0,0,${overlay})), url("${image}")` : undefined,
      }}
    >
      <h2 className="bs-banner-title">{str(props.title)}</h2>
      {str(props.subtitle) && <p className="bs-banner-subtitle">{str(props.subtitle)}</p>}
    </div>
  )
}

export function ButtonView({ props }: { props: Props }) {
  // No label = no link: an unnamed link is read as just "link" (the editor's accessibility check asks for the label).
  if (!str(props.label).trim()) return null
  return (
    <div style={{ textAlign: (str(props.alignment) || 'left') as 'left' }}>
      <SmartLink href={str(props.url)} className={props.style === 'default' ? 'bs-button bs-button-default' : 'bs-button bs-button-primary'}>
        {str(props.label)}
      </SmartLink>
    </div>
  )
}

export function CallToActionView({ props }: { props: Props }) {
  const image = useFileUrl(str(props.imageFileId) || undefined)
  return (
    <div className={`bs-cta ${image ? 'bs-banner-image' : bgClass(props.background ?? 'soft')}`} style={{ textAlign: (str(props.alignment) || 'center') as 'center', backgroundImage: image ? `linear-gradient(rgba(0,0,0,.45),rgba(0,0,0,.45)), url("${image}")` : undefined }}>
      <p className="bs-cta-text">{str(props.text)}</p>
      {str(props.buttonLabel).trim() && (
        <SmartLink href={str(props.url)} className="bs-button bs-button-primary">
          {str(props.buttonLabel)}
        </SmartLink>
      )}
    </div>
  )
}

const ASPECTS: Record<string, string | undefined> = { original: undefined, '16:9': '16 / 9', '4:3': '4 / 3', '3:2': '3 / 2', '1:1': '1 / 1' }

function Img({ fileId, alt, aspect, focalX, focalY }: { fileId: string; alt: string; aspect?: string; focalX?: number; focalY?: number }) {
  const url = useFileUrl(fileId)
  const ratio = ASPECTS[aspect ?? 'original']
  if (!url) return <Skeleton.Image active style={{ width: '100%', height: 160 }} />
  return (
    <img
      src={url}
      alt={alt}
      loading="lazy"
      className="bs-img"
      style={{ aspectRatio: ratio, objectFit: ratio ? 'cover' : undefined, objectPosition: `${focalX ?? 50}% ${focalY ?? 50}%` }}
    />
  )
}

export function ImageView({ props }: { props: Props }) {
  const img = <Img fileId={str(props.fileId)} alt={str(props.alt)} aspect={str(props.aspect)} focalX={num(props.focalX, 50)} focalY={num(props.focalY, 50)} />
  return (
    <figure className="bs-figure">
      {str(props.link) ? <SmartLink href={str(props.link)}>{img}</SmartLink> : img}
      {str(props.caption) && <figcaption>{str(props.caption)}</figcaption>}
    </figure>
  )
}

interface GalleryImage {
  fileId: string
  alt?: string
  caption?: string
  link?: string
}

export function ImageGalleryView({ props }: { props: Props }) {
  const images = (Array.isArray(props.images) ? props.images : []) as GalleryImage[]
  const layout = str(props.layout) || 'grid'
  const item = (img: GalleryImage) => (
    <figure className="bs-figure" key={img.fileId}>
      {img.link ? <SmartLink href={img.link}><Img fileId={img.fileId} alt={img.alt ?? ''} aspect="4:3" /></SmartLink> : <Img fileId={img.fileId} alt={img.alt ?? ''} aspect="4:3" />}
      {img.caption && <figcaption>{img.caption}</figcaption>}
    </figure>
  )
  if (images.length === 0) return <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} />
  if (layout === 'carousel')
    return (
      <Carousel arrows dots className="bs-carousel">
        {images.map((img) => (
          <div key={img.fileId}>{item(img)}</div>
        ))}
      </Carousel>
    )
  return <div className={layout === 'tiles' ? 'bs-gallery bs-gallery-tiles' : 'bs-gallery'}>{images.map(item)}</div>
}

interface HeroItem {
  title: string
  description?: string
  fileId?: string
  link?: string
  buttonLabel?: string
}

function HeroTile({ item, big }: { item: HeroItem; big?: boolean }) {
  const url = useFileUrl(item.fileId)
  const body = (
    <div className={big ? 'bs-hero-tile bs-hero-big' : 'bs-hero-tile'} style={{ backgroundImage: url ? `linear-gradient(transparent 40%, rgba(0,0,0,.65)), url("${url}")` : undefined }}>
      <div className="bs-hero-text">
        <div className="bs-hero-title">{item.title}</div>
        {item.description && <div className="bs-hero-desc">{item.description}</div>}
        {item.buttonLabel && <span className="bs-button bs-button-primary">{item.buttonLabel}</span>}
      </div>
    </div>
  )
  return item.link ? <SmartLink href={item.link}>{body}</SmartLink> : body
}

export function HeroView({ props }: { props: Props }) {
  const items = (Array.isArray(props.items) ? props.items : []) as HeroItem[]
  if (props.layout === 'layers') return <div className="bs-hero-layers">{items.map((it, i) => <HeroTile key={i} item={it} big />)}</div>
  return (
    <div className={`bs-hero-tiles bs-hero-n${items.length}`}>
      {items.map((it, i) => (
        <HeroTile key={i} item={it} big={i === 0 && items.length > 1} />
      ))}
    </div>
  )
}

export function VideoView({ props }: { props: Props }) {
  const url = useFileUrl(str(props.fileId), true)
  return (
    <figure className="bs-figure">
      {props.showTitle !== false && str(props.title) && <Typography.Title level={5}>{str(props.title)}</Typography.Title>}
      {url ? <video src={url} controls preload="metadata" className="bs-video" aria-label={str(props.title)} /> : <Skeleton.Node active style={{ width: '100%', height: 200 }} />}
    </figure>
  )
}

export function EmbedView({ props }: { props: Props }) {
  // The src was checked on the server (https, allowed hosts); the frame cannot reach BlueSite's page (other origin, sandbox).
  return (
    <iframe
      src={str(props.src)}
      title={str(props.title)}
      className="bs-embed"
      style={{ height: num(props.height, 400) }}
      sandbox="allow-scripts allow-same-origin allow-popups allow-presentation allow-forms"
      referrerPolicy="strict-origin-when-cross-origin"
      loading="lazy"
      allowFullScreen
    />
  )
}

export function FileViewerView({ props }: { props: Props }) {
  const { t } = useTranslation()
  const url = useFileUrl(str(props.fileId), true)
  return (
    <Card size="small" title={<><FileOutlined /> {t('pages.webParts.fileViewer')}</>} extra={<Link to={`/files/${str(props.fileId)}`}>{t('pages.fileViewer.open')}</Link>}>
      {url ? <iframe src={url} title={t('pages.webParts.fileViewer')} className="bs-embed" style={{ height: num(props.height, 500) }} sandbox="allow-same-origin allow-scripts allow-popups" /> : <Skeleton active />}
    </Card>
  )
}

export function DocumentLibraryView({ props }: { props: Props }) {
  const { site } = useWebPartEnv()
  const { t } = useTranslation()
  const libraryId = str(props.libraryId)
  const count = num(props.itemCount, 10)
  const contents = useQuery({ queryKey: siteKeys.contents(site.id), queryFn: () => getSiteContents(site.id) })
  // The default library is the Space's root; a library of its own is a top folder.
  const folderId = contents.data?.libraries.find((l) => l.id === libraryId)?.folderId ?? null
  const items = useQuery({
    queryKey: ['pages', 'doclib', site.spaceId, libraryId, count, folderId],
    queryFn: () => listItems(site.spaceId, { folderId, page: 1, pageSize: count, sort: '-updatedAt' }),
    enabled: !!contents.data,
  })
  return (
    <Card size="small" title={str(props.title) || t('pages.webParts.documentLibrary')} extra={<Link to={`/sites/${site.alias}/lib/${libraryId}`}>{t('pages.seeAll')}</Link>}>
      <Table
        size="small"
        rowKey="id"
        loading={items.isLoading}
        pagination={false}
        dataSource={items.data?.items ?? []}
        scroll={{ x: 360 }}
        columns={[
          {
            title: t('sites.contents.name'),
            dataIndex: 'name',
            render: (v: string, r) => (r.type === 'folder' ? <Link to={`/sites/${site.alias}/lib/${libraryId}?folder=${r.id}`}><FolderOutlined /> {v}</Link> : <Link to={`/files/${r.id}`}><FileOutlined /> {v}</Link>),
          },
          { title: t('sites.contents.modified'), dataIndex: 'updatedAt', render: (v: string | null, r) => formatDateTime(v ?? r.createdAt), width: 150 },
        ]}
      />
    </Card>
  )
}

export function PagePropertiesView({ props }: { props: Props }) {
  const { page } = useWebPartEnv()
  const { t } = useTranslation()
  const wanted = (Array.isArray(props.columns) ? props.columns : []) as string[]
  if (!page) return null
  const rows: { key: string; label: string; value: string }[] = [
    { key: 'author', label: t('pages.properties.author'), value: page.summary.authorName ?? '' },
    { key: 'modified', label: t('pages.properties.modified'), value: formatDateTime(page.summary.modifiedAt) },
    { key: 'published', label: t('pages.properties.published'), value: formatDateTime(page.summary.publishedAt) },
    { key: 'description', label: t('pages.properties.description'), value: page.summary.description ?? '' },
    ...Object.entries(page.properties).map(([k, v]) => ({ key: k, label: k, value: Array.isArray(v) ? v.join(', ') : String(v ?? '') })),
  ].filter((r) => wanted.length === 0 || wanted.includes(r.key))
  return (
    <Card size="small" title={str(props.title) || t('pages.webParts.pageProperties')}>
      <dl className="bs-props">
        {rows.map((r) => (
          <div key={r.key}>
            <dt>{r.label}</dt>
            <dd>{r.value || '—'}</dd>
          </div>
        ))}
      </dl>
    </Card>
  )
}

/** SharePoint's "List properties" (SP-110): the fields of the item picked in a List web part of the same list on the page (the first item until one is picked). */
export function ListPropertiesView({ props }: { props: Props }) {
  const { site } = useWebPartEnv()
  const { t } = useTranslation()
  const listId = str(props.listId)
  const wanted = (Array.isArray(props.columns) ? props.columns : []) as string[]
  useListConsumer(listId)
  const picked = useListSelection((s) => s.selected[listId])
  const list = useQuery({ queryKey: listKeys.list(listId), queryFn: () => getList(listId), enabled: !!listId, retry: 0 })
  const columns = useQuery({ queryKey: listKeys.columns(listId), queryFn: () => listColumns(listId), enabled: list.isSuccess })
  const first = useQuery({
    queryKey: ['lists', listId, 'items', 'webpart', 'first'],
    queryFn: () => queryItems(listId, { pageSize: 1, includeTotal: false, noGroups: true }),
    enabled: list.isSuccess && !picked,
  })
  const itemId = picked ?? first.data?.items[0]?.id
  const item = useQuery({ queryKey: ['lists', 'item', itemId], queryFn: () => getItem(itemId!), enabled: list.isSuccess && !!itemId, retry: 0 })
  if (!listId) return <Empty description={t('pages.pane.chooseList')} />
  if (list.isError) return null
  const page = item.data
  const shown = page?.items[0]
  const cols = (columns.data ?? []).filter((c) => (wanted.length ? wanted.includes(c.key) : !c.hidden))
  const ordered = wanted.length ? wanted.map((k) => cols.find((c) => c.key === k)).filter((c) => !!c) : cols
  return (
    <Card
      size="small"
      title={str(props.title) || (shown ? itemTitle(shown) : t('pages.webParts.listProperties'))}
      extra={shown && <Link to={`/sites/${site.alias}/lists/${listId}?item=${shown.id}`}>{t('pages.listProperties.open')}</Link>}
    >
      {item.isLoading || first.isLoading ? (
        <Skeleton active />
      ) : !shown || !page ? (
        <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('pages.listProperties.empty')} />
      ) : (
        <dl className="bs-props" aria-live="polite">
          {ordered.map((c) => (
            <div key={c.key}>
              <dt>{c.name}</dt>
              <dd>{displayValue(c, c.key, shown, page, t) || '—'}</dd>
            </div>
          ))}
        </dl>
      )}
    </Card>
  )
}

export function RecentDocumentsView({ props }: { props: Props }) {
  const { site } = useWebPartEnv()
  const { t } = useTranslation()
  const count = num(props.count, 6)
  const docs = useQuery({ queryKey: pageKeys.recent(site.id, count), queryFn: () => recentDocuments(site.id, count) })
  const filmstrip = props.layout === 'filmstrip'
  return (
    <Card size="small" title={str(props.title) || t('pages.webParts.recentDocuments')}>
      {docs.isLoading ? (
        <Skeleton active />
      ) : (docs.data ?? []).length === 0 ? (
        <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('pages.recent.empty')} />
      ) : filmstrip ? (
        <div className="bs-filmstrip">
          {docs.data!.map((d) => (
            <Link key={d.id} to={`/files/${d.id}`} className="bs-filmstrip-item">
              {d.thumbnailUrl ? <img src={d.thumbnailUrl} alt="" /> : <FileOutlined style={{ fontSize: 40 }} />}
              <Typography.Text ellipsis>{d.name}</Typography.Text>
            </Link>
          ))}
        </div>
      ) : (
        <SimpleList
          size="small"
          dataSource={docs.data}
          renderItem={(d) => (
            <SimpleList.Item>
              <SimpleList.Item.Meta
                avatar={<FileOutlined />}
                title={<Link to={`/files/${d.id}`}>{d.name}</Link>}
                description={`${d.modifiedBy ?? ''} · ${formatDateTime(d.modifiedAt)}`}
              />
            </SimpleList.Item>
          )}
        />
      )}
      <Button type="link" style={{ padding: 0 }} href={`/sites/${site.alias}/contents`}>
        {t('pages.seeAll')}
      </Button>
    </Card>
  )
}

/** "Danh sách" web part (Phase 3): a view of a list of the site. Without access the list API answers 404 and nothing shows. */
export function ListWebPartView({ props }: { props: Props }) {
  const { site } = useWebPartEnv()
  const { t } = useTranslation()
  const listId = str(props.listId)
  const viewId = str(props.viewId) || null
  const count = num(props.itemCount, 10)
  const list = useQuery({ queryKey: listKeys.list(listId), queryFn: () => getList(listId), enabled: !!listId, retry: 0 })
  const columns = useQuery({ queryKey: listKeys.columns(listId), queryFn: () => listColumns(listId), enabled: list.isSuccess })
  const items = useQuery({
    queryKey: ['lists', listId, 'items', 'webpart', viewId, count],
    queryFn: () => queryItems(listId, { viewId, pageSize: count, includeTotal: false, noGroups: true }),
    enabled: list.isSuccess,
  })
  // Connected to a "List properties" web part (SP-110): picking a row shows that item there.
  const connected = useListSelection((s) => (s.consumers[listId] ?? 0) > 0)
  const picked = useListSelection((s) => s.selected[listId])
  const select = useListSelection((s) => s.select)
  if (!listId) return <Empty description={t('pages.pane.chooseList')} />
  if (list.isError) return null
  const page = items.data
  const cols = columns.data ?? []
  const keys = (page && cols.length ? ['title', ...cols.filter((c) => c.key !== 'title' && !c.hidden).slice(0, 3).map((c) => c.key)] : ['title'])
  return (
    <Card size="small" title={str(props.title) || list.data?.title} extra={<Link to={`/sites/${site.alias}/lists/${listId}${viewId ? `?view=${viewId}` : ''}`}>{t('pages.seeAll')}</Link>}>
      <Table
        size="small"
        rowKey="id"
        loading={items.isLoading}
        pagination={false}
        dataSource={page?.items ?? []}
        scroll={{ x: 360 }}
        rowSelection={
          connected
            ? {
                type: 'radio',
                selectedRowKeys: [picked ?? page?.items[0]?.id ?? ''],
                onChange: (keys) => keys[0] && select(listId, String(keys[0])),
                columnTitle: <span className="bs-sr-only">{t('pages.listProperties.pick')}</span>,
                getCheckboxProps: (item) => ({ 'aria-label': itemTitle(item) }),
              }
            : undefined
        }
        onRow={connected ? (item) => ({ onClick: () => select(listId, item.id) }) : undefined}
        columns={keys.map((k, i) => ({
          key: k,
          title: fieldName(k, cols, t),
          render: (_: unknown, item: NonNullable<typeof page>['items'][number]) =>
            i === 0 ? <Link to={`/sites/${site.alias}/lists/${listId}?item=${item.id}`}>{itemTitle(item)}</Link> : displayValue(cols.find((c) => c.key === k), k, item, page!, t),
        }))}
      />
    </Card>
  )
}

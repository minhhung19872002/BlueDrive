import type { ComponentType, ReactNode } from 'react'
import {
  AppstoreAddOutlined,
  AppstoreOutlined,
  BarsOutlined,
  CodeOutlined,
  ColumnHeightOutlined,
  FileMarkdownOutlined,
  FileOutlined,
  FolderOpenOutlined,
  FontSizeOutlined,
  HistoryOutlined,
  LinkOutlined,
  LineOutlined,
  NotificationOutlined,
  OrderedListOutlined,
  PictureOutlined,
  IdcardOutlined,
  ProfileOutlined,
  StarOutlined,
  VideoCameraOutlined,
  UnorderedListOutlined,
  ReadOutlined,
  CalendarOutlined,
  GlobalOutlined,
  ThunderboltOutlined,
  BookOutlined,
  FieldTimeOutlined,
  ClockCircleOutlined,
  TeamOutlined,
  ApartmentOutlined,
  BarChartOutlined,
} from '@ant-design/icons'
import { CODE_LANGUAGES, type Field } from './fields'
import * as V from './views'
import * as V4 from './views4'
import { CustomWebPartView } from './customView'

export interface WebPartDefinition {
  group: 'text' | 'media' | 'data' | 'news' | 'people' | 'custom'
  icon: ReactNode
  /** i18n key of the name shown in the toolbox. */
  label: string
  defaults: () => Record<string, unknown>
  View: ComponentType<{ props: Record<string, unknown> }>
  fields: Field[]
  /** Edited inline on the canvas (rich text) rather than only in the pane. */
  inline?: boolean
}

const ALIGN = ['left', 'center', 'right']
const BACKGROUNDS = ['none', 'neutral', 'soft', 'strong']
const IMAGE_ITEM: Field[] = [
  { key: 'fileId', label: 'pages.pane.image', kind: 'image' },
  { key: 'alt', label: 'pages.pane.alt', kind: 'text', max: 500 },
  { key: 'caption', label: 'pages.pane.caption', kind: 'text', max: 500 },
  { key: 'link', label: 'pages.pane.link', kind: 'text', max: 2000 },
]

/**
 * The browser's registry of web parts (spec 11): component and property pane per type. The server has the schemas and the cleaning
 * (src/BlueDrive.Application/Features/Pages/WebPartRegistry.cs); PageContentTests checks both list the same keys — one key per line below.
 */
export const webParts: Record<string, WebPartDefinition> = {
  text: { group: 'text', icon: <FontSizeOutlined />, label: 'pages.webParts.text', defaults: () => ({ html: '' }), View: V.TextView, fields: [], inline: true },
  markdown: {
    group: 'text', icon: <FileMarkdownOutlined />, label: 'pages.webParts.markdown', defaults: () => ({ source: '' }), View: V.MarkdownView,
    fields: [{ key: 'source', label: 'pages.pane.markdown', kind: 'textarea', rows: 12, max: 100000 }],
  },
  code: {
    group: 'text', icon: <CodeOutlined />, label: 'pages.webParts.code', defaults: () => ({ code: '', language: 'plaintext', lineNumbers: true }), View: V.CodeView,
    fields: [
      { key: 'language', label: 'pages.pane.language', kind: 'select', options: CODE_LANGUAGES },
      { key: 'code', label: 'pages.pane.code', kind: 'textarea', rows: 12, max: 100000 },
      { key: 'lineNumbers', label: 'pages.pane.lineNumbers', kind: 'switch' },
      { key: 'wrap', label: 'pages.pane.wrap', kind: 'switch' },
    ],
  },
  divider: { group: 'text', icon: <LineOutlined />, label: 'pages.webParts.divider', defaults: () => ({ width: 100 }), View: V.DividerView, fields: [{ key: 'width', label: 'pages.pane.widthPercent', kind: 'number', min: 10, max: 100 }] },
  spacer: { group: 'text', icon: <ColumnHeightOutlined />, label: 'pages.webParts.spacer', defaults: () => ({ height: 40 }), View: V.SpacerView, fields: [{ key: 'height', label: 'pages.pane.height', kind: 'number', min: 8, max: 400 }] },
  toc: {
    group: 'text', icon: <OrderedListOutlined />, label: 'pages.webParts.toc', defaults: () => ({ levels: 2, title: '' }), View: V.TocView,
    fields: [{ key: 'title', label: 'pages.pane.title', kind: 'text', max: 100 }, { key: 'levels', label: 'pages.pane.levels', kind: 'number', min: 1, max: 3 }],
  },
  banner: {
    group: 'text', icon: <NotificationOutlined />, label: 'pages.webParts.banner', defaults: () => ({ title: '', background: 'strong', alignment: 'left' }), View: V.BannerView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'subtitle', label: 'pages.pane.subtitle', kind: 'text', max: 500 },
      { key: 'background', label: 'pages.pane.background', kind: 'select', options: BACKGROUNDS },
      { key: 'imageFileId', label: 'pages.pane.image', kind: 'image' },
      { key: 'overlay', label: 'pages.pane.overlay', kind: 'number', min: 0, max: 100 },
      { key: 'alignment', label: 'pages.pane.alignment', kind: 'select', options: ALIGN },
    ],
  },
  button: {
    group: 'text', icon: <LinkOutlined />, label: 'pages.webParts.button', defaults: () => ({ label: '', url: '/', alignment: 'left', style: 'primary' }), View: V.ButtonView,
    fields: [
      { key: 'label', label: 'pages.pane.label', kind: 'text', max: 80 },
      { key: 'url', label: 'pages.pane.link', kind: 'text', max: 2000, hint: 'sites.nav.urlHint' },
      { key: 'alignment', label: 'pages.pane.alignment', kind: 'select', options: ALIGN },
      { key: 'style', label: 'pages.pane.style', kind: 'select', options: ['primary', 'default'] },
    ],
  },
  callToAction: {
    group: 'text', icon: <StarOutlined />, label: 'pages.webParts.callToAction', defaults: () => ({ text: '', buttonLabel: '', url: '/', background: 'soft', alignment: 'center' }),
    View: V.CallToActionView,
    fields: [
      { key: 'text', label: 'pages.pane.text', kind: 'textarea', rows: 3, max: 500 },
      { key: 'buttonLabel', label: 'pages.pane.label', kind: 'text', max: 80 },
      { key: 'url', label: 'pages.pane.link', kind: 'text', max: 2000, hint: 'sites.nav.urlHint' },
      { key: 'background', label: 'pages.pane.background', kind: 'select', options: BACKGROUNDS },
      { key: 'imageFileId', label: 'pages.pane.image', kind: 'image' },
      { key: 'alignment', label: 'pages.pane.alignment', kind: 'select', options: ALIGN },
    ],
  },
  image: {
    group: 'media', icon: <PictureOutlined />, label: 'pages.webParts.image', defaults: () => ({ aspect: 'original', focalX: 50, focalY: 50 }), View: V.ImageView,
    fields: [
      ...IMAGE_ITEM,
      { key: 'aspect', label: 'pages.pane.aspect', kind: 'select', options: ['original', '16:9', '4:3', '3:2', '1:1'] },
      { key: 'focalX', label: 'pages.pane.focalX', kind: 'number', min: 0, max: 100 },
      { key: 'focalY', label: 'pages.pane.focalY', kind: 'number', min: 0, max: 100 },
    ],
  },
  imageGallery: {
    group: 'media', icon: <AppstoreOutlined />, label: 'pages.webParts.imageGallery', defaults: () => ({ layout: 'grid', images: [] }), View: V.ImageGalleryView,
    fields: [
      { key: 'layout', label: 'pages.pane.layout', kind: 'select', options: ['grid', 'carousel', 'tiles'] },
      { key: 'images', label: 'pages.pane.images', kind: 'list', fields: IMAGE_ITEM, itemLabel: 'pages.pane.image', maxItems: 100 },
    ],
  },
  hero: {
    group: 'media', icon: <ProfileOutlined />, label: 'pages.webParts.hero', defaults: () => ({ layout: 'tiles', items: [{ title: '' }] }), View: V.HeroView,
    fields: [
      { key: 'layout', label: 'pages.pane.layout', kind: 'select', options: ['tiles', 'layers'] },
      {
        key: 'items', label: 'pages.pane.tiles', kind: 'list', itemLabel: 'pages.pane.tile', maxItems: 5, newItem: { title: '' },
        fields: [
          { key: 'title', label: 'pages.pane.title', kind: 'text', max: 100 },
          { key: 'description', label: 'pages.pane.description', kind: 'text', max: 300 },
          { key: 'fileId', label: 'pages.pane.image', kind: 'image' },
          { key: 'link', label: 'pages.pane.link', kind: 'text', max: 2000 },
          { key: 'buttonLabel', label: 'pages.pane.label', kind: 'text', max: 80 },
        ],
      },
    ],
  },
  video: {
    group: 'media', icon: <VideoCameraOutlined />, label: 'pages.webParts.video', defaults: () => ({ showTitle: true }), View: V.VideoView,
    fields: [
      { key: 'fileId', label: 'pages.pane.video', kind: 'file', accept: 'video/*' },
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'showTitle', label: 'pages.pane.showTitle', kind: 'switch' },
    ],
  },
  embed: {
    group: 'media', icon: <CodeOutlined />, label: 'pages.webParts.embed', defaults: () => ({ source: '', title: '', height: 400 }), View: V.EmbedView,
    fields: [
      { key: 'source', label: 'pages.pane.embedSource', kind: 'textarea', rows: 4, max: 4000, hint: 'pages.pane.embedHint' },
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 200 },
      { key: 'height', label: 'pages.pane.height', kind: 'number', min: 100, max: 2000 },
    ],
  },
  fileViewer: {
    group: 'data', icon: <FileOutlined />, label: 'pages.webParts.fileViewer', defaults: () => ({ height: 500 }), View: V.FileViewerView,
    fields: [{ key: 'fileId', label: 'pages.pane.file', kind: 'file', accept: '.pdf,.doc,.docx,.xls,.xlsx,.ppt,.pptx,image/*' }, { key: 'height', label: 'pages.pane.height', kind: 'number', min: 200, max: 2000 }],
  },
  documentLibrary: {
    group: 'data', icon: <FolderOpenOutlined />, label: 'pages.webParts.documentLibrary', defaults: () => ({ itemCount: 10 }), View: V.DocumentLibraryView,
    fields: [
      { key: 'libraryId', label: 'pages.pane.library', kind: 'library' },
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'itemCount', label: 'pages.pane.itemCount', kind: 'number', min: 5, max: 100 },
    ],
  },
  custom: {
    group: 'custom', icon: <AppstoreAddOutlined />, label: 'pages.webParts.custom', defaults: () => ({ properties: {} }), View: CustomWebPartView,
    fields: [
      { key: 'key', label: 'pages.pane.customWebPart', kind: 'customWebPart' },
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'properties', label: 'pages.pane.customProperties', kind: 'customProps' },
    ],
  },
  list: {
    group: 'data', icon: <UnorderedListOutlined />, label: 'pages.webParts.list', defaults: () => ({ itemCount: 10 }), View: V.ListWebPartView,
    fields: [
      { key: 'listId', label: 'pages.pane.list', kind: 'siteList' },
      { key: 'viewId', label: 'pages.pane.view', kind: 'listView' },
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'itemCount', label: 'pages.pane.itemCount', kind: 'number', min: 5, max: 100 },
    ],
  },
  news: {
    group: 'news', icon: <ReadOutlined />, label: 'pages.webParts.news', defaults: () => ({ source: 'site', layout: 'topStory', count: 4, showAddNews: true }), View: V4.NewsView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'source', label: 'pages.pane.newsSource', kind: 'select', options: ['site', 'sites', 'hub', 'all', 'forMe'] },
      { key: 'siteIds', label: 'pages.pane.sites', kind: 'sites' },
      { key: 'layout', label: 'pages.pane.layout', kind: 'select', options: ['topStory', 'list', 'sideBySide', 'carousel', 'tiles', 'filmstrip'] },
      { key: 'count', label: 'pages.pane.itemCount', kind: 'number', min: 1, max: 30 },
      { key: 'authorId', label: 'pages.pane.author', kind: 'person' },
      { key: 'showAddNews', label: 'pages.pane.showAddNews', kind: 'switch' },
      { key: 'pinnedIds', label: 'pages.pane.pinnedNews', kind: 'news', max: 10, hint: 'pages.pane.pinnedNewsHint' },
      { key: 'search', label: 'pages.pane.titleWords', kind: 'text', max: 200 },
      { key: 'withinDays', label: 'pages.pane.publishedWithinDays', kind: 'number', min: 1, max: 3650 },
      { key: 'propertyKey', label: 'pages.pane.pageProperty', kind: 'text', max: 64, hint: 'pages.pane.pagePropertyHint' },
      { key: 'propertyValue', label: 'pages.pane.pagePropertyValue', kind: 'text', max: 255 },
      { key: 'propertyKey2', label: 'pages.pane.pageProperty2', kind: 'text', max: 64 },
      { key: 'propertyValue2', label: 'pages.pane.pagePropertyValue2', kind: 'text', max: 255 },
      { key: 'propertyKey3', label: 'pages.pane.pageProperty3', kind: 'text', max: 64 },
      { key: 'propertyValue3', label: 'pages.pane.pagePropertyValue3', kind: 'text', max: 255 },
    ],
  },
  highlightedContent: {
    group: 'news', icon: <StarOutlined />, label: 'pages.webParts.highlightedContent', defaults: () => ({ scope: 'site', kinds: ['page', 'file'], layout: 'cards', count: 6, sort: 'modified' }),
    View: V4.HighlightedContentView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'scope', label: 'pages.pane.scope', kind: 'select', options: ['site', 'all'] },
      { key: 'kinds', label: 'pages.pane.kinds', kind: 'select', options: ['page', 'news', 'file', 'video', 'listItem'], multiple: true },
      { key: 'layout', label: 'pages.pane.layout', kind: 'select', options: ['cards', 'list', 'carousel'] },
      { key: 'sort', label: 'pages.pane.sort', kind: 'select', options: ['modified', 'created', 'title', 'views', 'trending'] },
      { key: 'withinDays', label: 'pages.pane.withinDays', kind: 'number', min: 1, max: 3650 },
      { key: 'search', label: 'pages.pane.search', kind: 'text', max: 200 },
      { key: 'count', label: 'pages.pane.itemCount', kind: 'number', min: 1, max: 200 },
    ],
  },
  events: {
    group: 'news', icon: <CalendarOutlined />, label: 'pages.webParts.events', defaults: () => ({ source: 'list', layout: 'cards', count: 4 }), View: V4.EventsView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'source', label: 'pages.pane.eventSource', kind: 'select', options: ['list', 'hub'] },
      { key: 'listId', label: 'pages.pane.eventList', kind: 'siteList' },
      { key: 'layout', label: 'pages.pane.layout', kind: 'select', options: ['cards', 'compact'] },
      { key: 'count', label: 'pages.pane.itemCount', kind: 'number', min: 1, max: 30 },
    ],
  },
  quickLinks: {
    group: 'news', icon: <ThunderboltOutlined />, label: 'pages.webParts.quickLinks', defaults: () => ({ layout: 'compact', items: [{ title: 'BlueSite', url: '/sites' }] }), View: V4.QuickLinksView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'layout', label: 'pages.pane.layout', kind: 'select', options: ['compact', 'filmstrip', 'grid', 'button', 'list', 'tiles'] },
      { key: 'items', label: 'pages.pane.links', kind: 'list', itemLabel: 'pages.pane.link', maxItems: 50, newItem: { title: '', url: 'https://' },
        fields: [
          { key: 'title', label: 'pages.pane.title', kind: 'text', max: 100 },
          { key: 'url', label: 'pages.pane.url', kind: 'text', max: 2000 },
          { key: 'description', label: 'pages.pane.description', kind: 'text', max: 300 },
          { key: 'fileId', label: 'pages.pane.image', kind: 'image' },
        ] },
    ],
  },
  link: {
    group: 'news', icon: <LinkOutlined />, label: 'pages.webParts.link', defaults: () => ({ url: 'https://' }), View: V4.LinkView,
    fields: [
      { key: 'url', label: 'pages.pane.url', kind: 'text', max: 2000 },
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'description', label: 'pages.pane.description', kind: 'textarea', max: 500, rows: 3 },
    ],
  },
  sites: {
    group: 'news', icon: <GlobalOutlined />, label: 'pages.webParts.sites', defaults: () => ({ source: 'following', count: 6, layout: 'cards' }), View: V4.SitesView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'source', label: 'pages.pane.sitesSource', kind: 'select', options: ['following', 'frequent', 'selected', 'hub'] },
      { key: 'siteIds', label: 'pages.pane.sites', kind: 'sites' },
      { key: 'layout', label: 'pages.pane.layout', kind: 'select', options: ['cards', 'compact'] },
      { key: 'count', label: 'pages.pane.itemCount', kind: 'number', min: 1, max: 30 },
    ],
  },
  siteActivity: {
    group: 'news', icon: <ClockCircleOutlined />, label: 'pages.webParts.siteActivity', defaults: () => ({ count: 10 }), View: V4.SiteActivityView,
    fields: [{ key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 }, { key: 'count', label: 'pages.pane.itemCount', kind: 'number', min: 1, max: 50 }],
  },
  savedForLater: {
    group: 'news', icon: <BookOutlined />, label: 'pages.webParts.savedForLater', defaults: () => ({ count: 5 }), View: V4.SavedForLaterView,
    fields: [{ key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 }, { key: 'count', label: 'pages.pane.itemCount', kind: 'number', min: 1, max: 30 }],
  },
  countdown: {
    group: 'news', icon: <FieldTimeOutlined />, label: 'pages.webParts.countdown', defaults: () => ({ target: new Date(Date.now() + 7 * 86_400_000).toISOString() }), View: V4.CountdownView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'target', label: 'pages.pane.target', kind: 'datetime' },
      { key: 'completedText', label: 'pages.pane.completedText', kind: 'text', max: 255 },
      { key: 'url', label: 'pages.pane.url', kind: 'text', max: 2000 },
    ],
  },
  worldClock: {
    group: 'news', icon: <ClockCircleOutlined />, label: 'pages.webParts.worldClock', defaults: () => ({ zones: [{ zone: 'Asia/Ho_Chi_Minh', label: 'Hanoi' }, { zone: 'Europe/London', label: 'London' }] }),
    View: V4.WorldClockView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'zones', label: 'pages.pane.zones', kind: 'list', itemLabel: 'pages.pane.zone', maxItems: 12, newItem: { zone: 'UTC' },
        fields: [{ key: 'zone', label: 'pages.pane.zone', kind: 'text', max: 64, hint: 'pages.pane.zoneHint' }, { key: 'label', label: 'pages.pane.label', kind: 'text', max: 60 }] },
    ],
  },
  people: {
    group: 'people', icon: <TeamOutlined />, label: 'pages.webParts.people', defaults: () => ({ userIds: [], layout: 'descriptive' }), View: V4.PeopleView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'userIds', label: 'pages.pane.people', kind: 'people' },
      { key: 'layout', label: 'pages.pane.layout', kind: 'select', options: ['compact', 'descriptive'] },
    ],
  },
  orgChart: {
    group: 'people', icon: <ApartmentOutlined />, label: 'pages.webParts.orgChart', defaults: () => ({ showReports: true }), View: V4.OrgChartView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'userId', label: 'pages.pane.person', kind: 'person' },
      { key: 'showReports', label: 'pages.pane.showReports', kind: 'switch' },
    ],
  },
  quickStats: {
    group: 'data', icon: <BarChartOutlined />, label: 'pages.webParts.quickStats', defaults: () => ({}), View: V4.QuickStatsView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'listId', label: 'pages.pane.list', kind: 'siteList' },
      { key: 'groupBy', label: 'pages.pane.groupBy', kind: 'text', max: 64, hint: 'pages.pane.groupByHint' },
      { key: 'display', label: 'pages.pane.statsDisplay', kind: 'select', options: ['numbers', 'bar', 'pie'], hint: 'pages.pane.statsDisplayHint' },
      { key: 'label', label: 'pages.pane.label', kind: 'text', max: 100 },
    ],
  },
  listProperties: {
    group: 'data', icon: <IdcardOutlined />, label: 'pages.webParts.listProperties', defaults: () => ({ columns: [] }), View: V.ListPropertiesView,
    fields: [
      { key: 'listId', label: 'pages.pane.list', kind: 'siteList', hint: 'pages.listProperties.hint' },
      { key: 'columns', label: 'pages.pane.columns', kind: 'listColumns' },
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
    ],
  },
  pageProperties: {
    group: 'data', icon: <BarsOutlined />, label: 'pages.webParts.pageProperties', defaults: () => ({ columns: [] }), View: V.PagePropertiesView,
    fields: [{ key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 }, { key: 'columns', label: 'pages.pane.columns', kind: 'tags', hint: 'pages.pane.columnsHint' }],
  },
  recentDocuments: {
    group: 'data', icon: <HistoryOutlined />, label: 'pages.webParts.recentDocuments', defaults: () => ({ count: 6, layout: 'compact' }), View: V.RecentDocumentsView,
    fields: [
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'count', label: 'pages.pane.itemCount', kind: 'number', min: 1, max: 30 },
      { key: 'layout', label: 'pages.pane.layout', kind: 'select', options: ['compact', 'filmstrip'] },
    ],
  },
}

export const WEB_PART_GROUPS = ['text', 'media', 'data', 'news', 'people', 'custom'] as const

import type { ComponentType, ReactNode } from 'react'
import {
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
  ProfileOutlined,
  StarOutlined,
  VideoCameraOutlined,
  UnorderedListOutlined,
} from '@ant-design/icons'
import { CODE_LANGUAGES, type Field } from './fields'
import * as V from './views'

export interface WebPartDefinition {
  group: 'text' | 'media' | 'data'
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
  list: {
    group: 'data', icon: <UnorderedListOutlined />, label: 'pages.webParts.list', defaults: () => ({ itemCount: 10 }), View: V.ListWebPartView,
    fields: [
      { key: 'listId', label: 'pages.pane.list', kind: 'siteList' },
      { key: 'viewId', label: 'pages.pane.view', kind: 'listView' },
      { key: 'title', label: 'pages.pane.title', kind: 'text', max: 255 },
      { key: 'itemCount', label: 'pages.pane.itemCount', kind: 'number', min: 5, max: 100 },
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

export const WEB_PART_GROUPS = ['text', 'media', 'data'] as const

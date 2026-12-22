import * as Y from 'yjs'
import { DOMParser as PmDomParser } from '@tiptap/pm/model'
import { getHTMLFromFragment } from '@tiptap/core'
import { prosemirrorToYXmlFragment, yXmlFragmentToProseMirrorRootNode } from '@tiptap/y-tiptap'
import type { GridBox, PageContent, PageSection, SectionLayout, TitleArea, WebPart } from '@/api/pages'
import { arrange, fromColumns, step, type Direction, type Placed } from '../flexGrid'
import { COLUMN_COUNT, COLUMN_SHARES } from '../pageLayout'
import { textSchema } from '../richText'

/*
 * The shared document of a page's live editing session (BlueSite Phase 11). Layout:
 *   meta      Y.Map    top-level values of the content except the sections (schemaVersion, titleArea …), plain JSON
 *   title     Y.Text   the page title (merged character by character)
 *   sections  Y.Array  of section maps: plain values + "columns" (Y.Array of Y.Array of web part maps)
 *   web part  Y.Map    plain values (id, type, audiences, grid) + "props" (Y.Map of plain JSON, merged key by key)
 *                      + "body" (Y.XmlFragment: the rich text of inline web parts, merged character by character by TipTap)
 * The server never reads it: editors turn it back into the page content (toContent) and auto-save that.
 */

/** Yjs client id of the document built from the working copy: every editor building it makes byte-for-byte the same updates. */
export const SEED_CLIENT = 1
/** Transaction origin of this editor's own changes (what the page's undo / redo tracks). */
export const LOCAL = 'local'

const INLINE_TYPES = new Set(['text'])

type Json = unknown
const same = (a: Json, b: Json) => JSON.stringify(a) === JSON.stringify(b)
const plain = <T,>(v: T): T => (v === undefined ? v : (JSON.parse(JSON.stringify(v)) as T))

export const sectionsOf = (doc: Y.Doc) => doc.getArray<Y.Map<unknown>>('sections')
export const metaOf = (doc: Y.Doc) => doc.getMap<unknown>('meta')
export const titleOf = (doc: Y.Doc) => doc.getText('title')

function htmlToNode(html: string) {
  const body = new window.DOMParser().parseFromString(`<body>${html}</body>`, 'text/html').body
  return PmDomParser.fromSchema(textSchema()).parse(body)
}

/** Fills an integrated web part map from a web part (inside a transaction). */
function fillWebPart(map: Y.Map<unknown>, wp: WebPart) {
  for (const [k, v] of Object.entries(wp)) if (k !== 'props' && v !== undefined) map.set(k, plain(v))
  const props = new Y.Map<unknown>()
  map.set('props', props)
  const inline = INLINE_TYPES.has(wp.type)
  for (const [k, v] of Object.entries(wp.props ?? {})) if (!(inline && k === 'html') && v !== undefined) props.set(k, plain(v))
  if (inline) {
    map.set('body', new Y.XmlFragment())
    prosemirrorToYXmlFragment(htmlToNode(String(wp.props?.html ?? '')), map.get('body') as Y.XmlFragment)
  }
}

function fillSection(map: Y.Map<unknown>, s: PageSection) {
  for (const [k, v] of Object.entries(s)) if (k !== 'columns' && v !== undefined) map.set(k, plain(v))
  const columns = new Y.Array<Y.Array<Y.Map<unknown>>>()
  map.set('columns', columns)
  s.columns.forEach((c, ci) => {
    columns.insert(ci, [new Y.Array<Y.Map<unknown>>()])
    const col = columns.get(ci)
    c.webParts.forEach((wp, wi) => {
      col.insert(wi, [new Y.Map<unknown>()])
      fillWebPart(col.get(wi), wp)
    })
  })
}

/** The first state of a session, built the same way in every browser from the working copy. */
export function seedUpdate(content: PageContent, title: string): Uint8Array {
  const doc = new Y.Doc()
  doc.clientID = SEED_CLIENT
  doc.transact(() => {
    const meta = metaOf(doc)
    for (const [k, v] of Object.entries(content)) if (k !== 'sections' && v !== undefined) meta.set(k, plain(v))
    titleOf(doc).insert(0, title)
    const sections = sectionsOf(doc)
    content.sections.forEach((s, i) => {
      sections.insert(i, [new Y.Map<unknown>()])
      fillSection(sections.get(i), s)
    })
  })
  const update = Y.encodeStateAsUpdate(doc)
  doc.destroy()
  return update
}

// ------------------------------------------------------------------------------------------------ reading

function webPartOf(map: Y.Map<unknown>): WebPart {
  const wp: Record<string, unknown> = {}
  map.forEach((v, k) => {
    if (k !== 'props' && k !== 'body') wp[k] = v
  })
  const props: Record<string, unknown> = {}
  ;(map.get('props') as Y.Map<unknown> | undefined)?.forEach((v, k) => (props[k] = v))
  const body = map.get('body')
  if (body instanceof Y.XmlFragment) props.html = fragmentHtml(body)
  return { ...(wp as unknown as WebPart), props }
}

/** The HTML of a rich text body (empty text → ""). */
export function fragmentHtml(body: Y.XmlFragment): string {
  const node = yXmlFragmentToProseMirrorRootNode(body, textSchema())
  const html = getHTMLFromFragment(node.content, textSchema())
  return html === '<p></p>' ? '' : html
}

function sectionOf(map: Y.Map<unknown>): PageSection {
  const s: Record<string, unknown> = {}
  map.forEach((v, k) => {
    if (k !== 'columns') s[k] = v
  })
  const columns = ((map.get('columns') as Y.Array<Y.Array<Y.Map<unknown>>> | undefined)?.toArray() ?? []).map((col) => ({ webParts: col.toArray().map(webPartOf) }))
  return { ...(s as unknown as PageSection), columns }
}

/** The page content the shared document holds (what is auto-saved and previewed). */
export function toContent(doc: Y.Doc): PageContent {
  const content: Record<string, unknown> = { schemaVersion: 1 }
  metaOf(doc).forEach((v, k) => (content[k] = v))
  return { ...(content as unknown as PageContent), sections: sectionsOf(doc).toArray().map(sectionOf) }
}

/** The rich text body of a web part, when it has one. */
export function bodyOf(doc: Y.Doc, webPartId: string): Y.XmlFragment | null {
  const at = locate(doc, webPartId)
  const body = at?.map.get('body')
  return body instanceof Y.XmlFragment ? body : null
}

// ------------------------------------------------------------------------------------------------ editing (by id: others edit at the same time)

function sectionIndex(doc: Y.Doc, id: string) {
  return sectionsOf(doc).toArray().findIndex((s) => s.get('id') === id)
}

function locate(doc: Y.Doc, webPartId: string) {
  const sections = sectionsOf(doc)
  for (let s = 0; s < sections.length; s++) {
    const columns = sections.get(s).get('columns') as Y.Array<Y.Array<Y.Map<unknown>>>
    for (let c = 0; c < columns.length; c++) {
      const col = columns.get(c)
      for (let i = 0; i < col.length; i++) if (col.get(i).get('id') === webPartId) return { s, c, i, col, columns, map: col.get(i) }
    }
  }
  return null
}

/** A copy of a web part map (for moves and duplicates: Yjs has no move). */
function cloneWebPart(map: Y.Map<unknown>, id?: string): Y.Map<unknown> {
  const copy = new Y.Map<unknown>()
  map.forEach((v, k) => {
    if (v instanceof Y.Map) {
      const m = new Y.Map<unknown>()
      v.forEach((pv, pk) => m.set(pk, plain(pv)))
      copy.set(k, m)
    } else if (v instanceof Y.XmlFragment) copy.set(k, v.clone())
    else copy.set(k, plain(v))
  })
  if (id) copy.set('id', id)
  return copy
}

function cloneSection(map: Y.Map<unknown>, newId: () => string, keepIds: boolean): Y.Map<unknown> {
  const copy = new Y.Map<unknown>()
  map.forEach((v, k) => {
    if (k === 'columns') {
      const cols = new Y.Array<Y.Array<Y.Map<unknown>>>()
      cols.push(
        (v as Y.Array<Y.Array<Y.Map<unknown>>>).toArray().map((col) => {
          const a = new Y.Array<Y.Map<unknown>>()
          a.push(col.toArray().map((wp) => cloneWebPart(wp, keepIds ? undefined : newId())))
          return a
        }),
      )
      copy.set('columns', cols)
    } else copy.set(k, plain(v))
  })
  if (!keepIds) copy.set('id', newId())
  return copy
}

export function setTitle(doc: Y.Doc, next: string) {
  const text = titleOf(doc)
  const cur = text.toString()
  if (cur === next) return
  // Replace only the changed middle part: two people typing in different places both keep their letters.
  let start = 0
  while (start < cur.length && start < next.length && cur[start] === next[start]) start++
  let end = 0
  while (end < cur.length - start && end < next.length - start && cur[cur.length - 1 - end] === next[next.length - 1 - end]) end++
  doc.transact(() => {
    text.delete(start, cur.length - start - end)
    text.insert(start, next.slice(start, next.length - end))
  }, LOCAL)
}

export function setTitleArea(doc: Y.Doc, area: TitleArea | undefined) {
  doc.transact(() => (area ? metaOf(doc).set('titleArea', plain(area)) : metaOf(doc).delete('titleArea')), LOCAL)
}

export function addSection(doc: Y.Doc, at: number, section: PageSection) {
  doc.transact(() => {
    const sections = sectionsOf(doc)
    const i = Math.min(at, sections.length)
    sections.insert(i, [new Y.Map<unknown>()])
    fillSection(sections.get(i), section)
  }, LOCAL)
}

export function updateSection(doc: Y.Doc, id: string, patch: Partial<PageSection>) {
  doc.transact(() => {
    const i = sectionIndex(doc, id)
    if (i < 0) return
    const map = sectionsOf(doc).get(i)
    for (const [k, v] of Object.entries(patch)) {
      if (k === 'columns' || k === 'id') continue
      if (v === undefined) map.delete(k)
      else if (!same(map.get(k), v)) map.set(k, plain(v))
    }
  }, LOCAL)
}

type PartMaps = Y.Array<Y.Map<unknown>>

/** What placing web parts needs to know of them. */
const boxesOf = (col: PartMaps) => col.toArray().map((m) => ({ id: m.get('id'), grid: m.get('grid') }) as WebPart)

function setPlaces(col: PartMaps, places: Map<string, GridBox>) {
  col.forEach((m) => {
    const grid = places.get(String(m.get('id')))
    if (grid && !same(m.get('grid'), grid)) m.set('grid', plain(grid))
  })
}

const placesOf = (placed: Placed[]) => new Map(placed.map((p) => [p.wp.id, p.grid]))

/** Puts one web part of a flexible section somewhere (dragged, resized); the ones in the way go below it. */
export function placeWebPart(doc: Y.Doc, id: string, grid: GridBox) {
  doc.transact(() => {
    const at = locate(doc, id)
    if (at) setPlaces(at.col, placesOf(arrange(boxesOf(at.col), { id, grid })))
  }, LOCAL)
}

/** A new layout keeps every web part: extra columns fold into the last kept one; a flexible section starts from where they stood. */
export function relayoutSection(doc: Y.Doc, id: string, layout: SectionLayout) {
  doc.transact(() => {
    const i = sectionIndex(doc, id)
    if (i < 0) return
    const map = sectionsOf(doc).get(i)
    const columns = map.get('columns') as Y.Array<Y.Array<Y.Map<unknown>>>
    const n = COLUMN_COUNT[layout]
    const from = map.get('layout') as SectionLayout
    if (from === layout) return
    const places = layout === 'flexible' ? fromColumns(columns.toArray().map((c) => ({ webParts: boxesOf(c) })), COLUMN_SHARES[from]) : null
    if (from === 'flexible') {
      const col = columns.get(0)
      const inOrder = arrange(boxesOf(col)).map((p) => {
        const copy = cloneWebPart(col.toArray().find((m) => m.get('id') === p.wp.id)!)
        copy.delete('grid')
        return copy
      })
      col.delete(0, col.length)
      col.push(inOrder)
    }
    while (columns.length < n) columns.push([new Y.Array<Y.Map<unknown>>()])
    if (columns.length > n) {
      const last = columns.get(n - 1)
      const moved = columns.toArray().slice(n).flatMap((c) => c.toArray().map((wp) => cloneWebPart(wp)))
      if (moved.length > 0) last.push(moved)
      columns.delete(n, columns.length - n)
    }
    if (places) setPlaces(columns.get(0), places)
    map.set('layout', layout)
  }, LOCAL)
}

export function moveSection(doc: Y.Doc, id: string, delta: number, newId: () => string) {
  doc.transact(() => {
    const sections = sectionsOf(doc)
    const i = sectionIndex(doc, id)
    const j = i + delta
    if (i < 0 || j < 0 || j >= sections.length) return
    const copy = cloneSection(sections.get(i), newId, true)
    sections.delete(i, 1)
    sections.insert(j, [copy])
  }, LOCAL)
}

export function duplicateSection(doc: Y.Doc, id: string, newId: () => string) {
  doc.transact(() => {
    const i = sectionIndex(doc, id)
    if (i < 0) return
    const copy = cloneSection(sectionsOf(doc).get(i), newId, false)
    copy.set('vertical', false)
    sectionsOf(doc).insert(i + 1, [copy])
  }, LOCAL)
}

export function removeSection(doc: Y.Doc, id: string) {
  doc.transact(() => {
    const i = sectionIndex(doc, id)
    if (i >= 0) sectionsOf(doc).delete(i, 1)
  }, LOCAL)
}

export function insertWebPart(doc: Y.Doc, sectionId: string, column: number, at: number, wp: WebPart) {
  doc.transact(() => {
    const s = sectionIndex(doc, sectionId)
    if (s < 0) return
    const columns = sectionsOf(doc).get(s).get('columns') as Y.Array<Y.Array<Y.Map<unknown>>>
    const col = columns.get(Math.min(column, columns.length - 1))
    const i = Math.min(at, col.length)
    col.insert(i, [new Y.Map<unknown>()])
    fillWebPart(col.get(i), wp)
  }, LOCAL)
}

/** Changes a web part's properties key by key (two people changing different properties both keep theirs). */
export function updateWebPart(doc: Y.Doc, id: string, patch: Partial<WebPart>) {
  doc.transact(() => {
    const at = locate(doc, id)
    if (!at) return
    const inline = INLINE_TYPES.has(String(at.map.get('type')))
    for (const [k, v] of Object.entries(patch)) {
      if (k === 'id' || k === 'type') continue
      if (k === 'props') {
        const props = at.map.get('props') as Y.Map<unknown>
        const next = (v ?? {}) as Record<string, unknown>
        for (const [pk, pv] of Object.entries(next)) {
          if (inline && pk === 'html') continue
          if (pv === undefined) props.delete(pk)
          else if (!same(props.get(pk), pv)) props.set(pk, plain(pv))
        }
        for (const pk of [...props.keys()]) if (!(pk in next)) props.delete(pk)
      } else if (v === undefined) at.map.delete(k)
      else if (!same(at.map.get(k), v)) at.map.set(k, plain(v))
    }
  }, LOCAL)
}

export function moveWebPart(doc: Y.Doc, id: string, dir: Direction) {
  doc.transact(() => {
    const at = locate(doc, id)
    if (!at) return
    const sections = sectionsOf(doc)
    if (sections.get(at.s).get('layout') === 'flexible') {
      setPlaces(at.col, placesOf(step(boxesOf(at.col), id, dir)))
      return
    }
    const copy = cloneWebPart(at.map)
    const put = (col: Y.Array<Y.Map<unknown>>, i: number) => col.insert(i, [copy])
    if (dir === 'up' || dir === 'down') {
      const j = at.i + (dir === 'up' ? -1 : 1)
      if (j >= 0 && j < at.col.length) {
        at.col.delete(at.i, 1)
        put(at.col, j)
      } else if (dir === 'up' && at.s > 0) {
        at.col.delete(at.i, 1)
        const prev = sections.get(at.s - 1).get('columns') as Y.Array<Y.Array<Y.Map<unknown>>>
        const last = prev.get(prev.length - 1)
        put(last, last.length)
      } else if (dir === 'down' && at.s < sections.length - 1) {
        at.col.delete(at.i, 1)
        put((sections.get(at.s + 1).get('columns') as Y.Array<Y.Array<Y.Map<unknown>>>).get(0), 0)
      }
    } else {
      const c = at.c + (dir === 'left' ? -1 : 1)
      if (c >= 0 && c < at.columns.length) {
        at.col.delete(at.i, 1)
        const target = at.columns.get(c)
        put(target, target.length)
      }
    }
  }, LOCAL)
}

export function duplicateWebPart(doc: Y.Doc, id: string, newId: string) {
  doc.transact(() => {
    const at = locate(doc, id)
    if (at) at.col.insert(at.i + 1, [cloneWebPart(at.map, newId)])
  }, LOCAL)
}

export function removeWebPart(doc: Y.Doc, id: string) {
  doc.transact(() => {
    const at = locate(doc, id)
    if (at) at.col.delete(at.i, 1)
  }, LOCAL)
}

/** Takes the HTML the server rendered (Markdown) into the document, outside the editor's undo history. */
export function applyServerHtml(doc: Y.Doc, html: Map<string, unknown>) {
  doc.transact(() => {
    for (const [id, value] of html) {
      const props = locate(doc, id)?.map.get('props') as Y.Map<unknown> | undefined
      if (props && !same(props.get('html'), value)) props.set('html', value)
    }
  }, 'server')
}

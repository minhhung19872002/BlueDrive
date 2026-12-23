import { useCallback, useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import { Alert, App, Avatar, Button, Checkbox, DatePicker, Drawer, Empty, Input, Modal, Popover, Select, Space, Spin, Tag, Tooltip, Typography, type InputRef } from 'antd'
import { AddonInput } from '@/components/WithAddon'
import SimpleList from '@/components/SimpleList'
import {
  ArrowDownOutlined,
  ArrowLeftOutlined,
  ArrowRightOutlined,
  ArrowUpOutlined,
  CopyOutlined,
  DeleteOutlined,
  DesktopOutlined,
  EyeOutlined,
  MobileOutlined,
  TabletOutlined,
  PlusOutlined,
  RedoOutlined,
  SearchOutlined,
  SettingOutlined,
  UndoOutlined,
} from '@ant-design/icons'
import type { Dayjs } from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useQueryClient } from '@tanstack/react-query'
import * as Y from 'yjs'
import { useAuthStore } from '@/stores/auth'
import { getErrorMessage as getApiErrorMessage } from '@/api/errors'
import { normalizeText } from '@/utils/tree'
import {
  autosavePage,
  checkOutPage,
  discardPage,
  pageKeys,
  publishPage,
  releasePage,
  saveDraft,
  type Page,
  type GridBox,
  type PageContent,
  type PageSection,
  type SectionLayout,
  type WebPart,
} from '@/api/pages'
import type { Site } from '@/api/sites'
import { checkAccessibility } from './accessibility'
import PageRenderer, { TitleAreaView, WebPartView } from './PageRenderer'
import FlexCanvas from './FlexCanvas'
import { arrange, fit, freePlace, GRID_COLUMNS } from './flexGrid'
import { COLUMN_COUNT, SECTION_COLUMNS, withAnchors } from './pageLayout'
import RichTextEditor from './RichTextEditor'
import { WebPartEnvContext } from './webparts/context'
import { AudiencePicker, PropertyPane } from './webparts/panes'
import { webParts, WEB_PART_GROUPS } from './webparts/registry'
import * as live from './live/liveDoc'
import { applyServerHtml, bodyOf, LOCAL, metaOf, sectionsOf, titleOf, toContent } from './live/liveDoc'
import { useLiveSession, type LivePerson } from './live/useLiveSession'

const newId = () => Math.random().toString(36).slice(2, 14)
const LAYOUTS: SectionLayout[] = ['one', 'two', 'three', 'oneThirdLeft', 'oneThirdRight', 'fullWidth', 'flexible']
const FULL_WIDTH_TYPES = ['hero', 'image', 'imageGallery', 'banner', 'embed', 'spacer', 'divider', 'text', 'callToAction']
const clone = <T,>(v: T): T => JSON.parse(JSON.stringify(v)) as T

type Selection = { kind: 'webPart'; id: string } | { kind: 'section'; id: string } | { kind: 'title' } | null

function locate(content: PageContent, id: string) {
  for (let s = 0; s < content.sections.length; s++)
    for (let c = 0; c < content.sections[s]!.columns.length; c++) {
      const i = content.sections[s]!.columns[c]!.webParts.findIndex((w) => w.id === id)
      if (i >= 0) return { s, c, i }
    }
  return null
}

/** Where a web part stands in its flexible section; null in other layouts. */
function placeOf(content: PageContent, id: string): GridBox | null {
  const at = locate(content, id)
  const section = at && content.sections[at.s]!
  return section?.layout === 'flexible' ? arrange(section.columns[0]!.webParts).find((p) => p.wp.id === id)!.grid : null
}

function Toolbox({ onPick, fullWidth, label, onClose }: { onPick: (type: string) => void; fullWidth: boolean; label: string; onClose: () => void }) {
  const { t } = useTranslation()
  const [q, setQ] = useState('')
  const input = useRef<InputRef>(null)
  // The popover mounts its content before showing it (autoFocus would fire too early): keyboard users land in the search field.
  useEffect(() => {
    const id = window.setTimeout(() => input.current?.focus(), 50)
    return () => window.clearTimeout(id)
  }, [])
  const entries = Object.entries(webParts).filter(([k, d]) => (!fullWidth || FULL_WIDTH_TYPES.includes(k)) && normalizeText(t(d.label)).includes(normalizeText(q.trim())))
  return (
    <div style={{ width: 300 }} role="dialog" aria-label={label} onKeyDown={(e) => e.key === 'Escape' && (e.stopPropagation(), onClose())}>
      <Input ref={input} prefix={<SearchOutlined aria-hidden />} allowClear placeholder={t('pages.editor.searchWebParts')} onChange={(e) => setQ(e.target.value)} aria-label={t('pages.editor.searchWebParts')} />
      {WEB_PART_GROUPS.map((g) => {
        const list = entries.filter(([, d]) => d.group === g)
        if (list.length === 0) return null
        return (
          <div key={g} style={{ marginTop: 8 }}>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t(`pages.groups.${g}`)}
            </Typography.Text>
            <div className="bs-toolbox-grid">
              {list.map(([k, d]) => (
                <button key={k} type="button" className="bs-toolbox-item" onClick={() => onPick(k)}>
                  <span aria-hidden>{d.icon}</span>
                  <span>{t(d.label)}</span>
                </button>
              ))}
            </div>
          </div>
        )
      })}
    </div>
  )
}

function InsertButton({ onPick, fullWidth, label }: { onPick: (type: string) => void; fullWidth: boolean; label: string }) {
  const [open, setOpen] = useState(false)
  const trigger = useRef<HTMLButtonElement>(null)
  // Focus goes back to the "+" button when the picker closes without a pick (Escape, click outside).
  const close = () => {
    setOpen(false)
    trigger.current?.focus()
  }
  return (
    <div className="bs-insert">
      <Popover
        open={open}
        onOpenChange={(v) => (v ? setOpen(true) : close())}
        trigger="click"
        destroyOnHidden
        content={<Toolbox fullWidth={fullWidth} label={label} onClose={close} onPick={(k) => (setOpen(false), onPick(k))} />}
      >
        <Button ref={trigger} shape="circle" size="small" icon={<PlusOutlined />} aria-label={label} aria-haspopup="dialog" aria-expanded={open} />
      </Popover>
    </div>
  )
}

function SectionInsert({ onAdd }: { onAdd: (layout: SectionLayout) => void }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const trigger = useRef<HTMLButtonElement>(null)
  const list = useRef<HTMLDivElement>(null)
  // Same keyboard contract as the web part picker: focus on the first layout, Escape / click outside back to the button.
  useEffect(() => {
    if (!open) return
    const id = window.setTimeout(() => list.current?.querySelector('button')?.focus(), 50)
    return () => window.clearTimeout(id)
  }, [open])
  const close = () => {
    setOpen(false)
    trigger.current?.focus()
  }
  return (
    <div className="bs-insert bs-insert-section">
      <Popover
        open={open}
        onOpenChange={(v) => (v ? setOpen(true) : close())}
        trigger="click"
        content={
          <div ref={list} role="dialog" aria-label={t('pages.editor.addSection')} onKeyDown={(e) => e.key === 'Escape' && (e.stopPropagation(), close())}>
            <Space direction="vertical">
              {LAYOUTS.map((l) => (
                <Button key={l} block onClick={() => (setOpen(false), onAdd(l))}>
                  {t(`pages.layouts.${l}`)}
                </Button>
              ))}
            </Space>
          </div>
        }
      >
        <Button ref={trigger} size="small" icon={<PlusOutlined />} aria-haspopup="dialog" aria-expanded={open}>
          {t('pages.editor.addSection')}
        </Button>
      </Popover>
    </div>
  )
}

/** Page editing (S-204, S-205, S-206): live co-authoring (Phase 11), auto-save, undo / redo, sections and web parts, property pane, preview,
 * accessibility check, publish. Every change goes into the page's shared document (live/liveDoc.ts); the others see it as it happens. */
export default function PageEditor({ site, page, onExit }: { site: Site; page: Page; onExit: () => void }) {
  const { t } = useTranslation()
  const { message, modal } = App.useApp()
  const qc = useQueryClient()
  const me = useAuthStore((s) => s.user)
  const [content, setContent] = useState<PageContent>(() => clone(page.content))
  const [title, setTitleState] = useState(page.summary.title)
  const [selection, setSelection] = useState<Selection>(null)
  const onRestart = useCallback((by: string | null) => void message.info(t(by ? 'pages.live.restartedBy' : 'pages.live.restarted')), [message, t])
  const { session, error: liveError, people, select, flush } = useLiveSession(page.summary.id, { id: me?.id, name: me?.fullName ?? '' }, onRestart)
  const doc = session?.doc
  // Keyboard: focus moves to a web part (a new one, or back to it when its pane closes) without the focus reopening the pane.
  const quietFocus = useRef(false)
  // A new web part is drawn once the shared document is read again (next frame): try for a few frames.
  const focusWebPart = (id: string, quiet: boolean, tries = 10) =>
    window.requestAnimationFrame(() => {
      const el = document.querySelector<HTMLElement>(`[data-wp-id="${id}"]`)
      if (!el) {
        if (tries > 0) focusWebPart(id, quiet, tries - 1)
        return
      }
      quietFocus.current = quiet
      el.focus()
      quietFocus.current = false
    })
  // "Properties" (keyboard): into the pane's first field; Escape there comes back to the web part.
  const focusPane = () =>
    window.requestAnimationFrame(() =>
      document.querySelector<HTMLElement>('.bs-pane .ant-drawer-body :is(input, textarea, button, [tabindex="0"]):not([disabled])')?.focus(),
    )
  const [dirty, setDirty] = useState(false)
  const [status, setStatus] = useState<'idle' | 'saving' | 'saved' | 'error'>('idle')
  const [preview, setPreview] = useState<'desktop' | 'tablet' | 'mobile' | null>(null)
  const [checking, setChecking] = useState(false)
  const [publishing, setPublishing] = useState(false)
  const [schedule, setSchedule] = useState<Dayjs | null>(null)
  const [comment, setComment] = useState('')
  const [canUndo, setCanUndo] = useState(false)
  const [canRedo, setCanRedo] = useState(false)
  const undoManager = useRef<Y.UndoManager | null>(null)

  // The shared document drives what is shown: every change (mine or someone else's) re-reads it, once per frame.
  useEffect(() => {
    if (!doc) return
    let frame = 0
    const read = () => {
      frame = 0
      setContent(toContent(doc))
      setTitleState(titleOf(doc).toString())
    }
    read()
    const onUpdate = (_: Uint8Array, origin: unknown) => {
      // My own changes (page structure, or my typing in a rich text) need saving; the others save theirs.
      if (origin !== 'remote' && origin !== 'seed' && origin !== 'server') setDirty(true)
      if (!frame) frame = window.requestAnimationFrame(read)
    }
    doc.on('update', onUpdate)
    const um = new Y.UndoManager([sectionsOf(doc), metaOf(doc), titleOf(doc)], { trackedOrigins: new Set([LOCAL]) })
    const stacks = () => (setCanUndo(um.undoStack.length > 0), setCanRedo(um.redoStack.length > 0))
    um.on('stack-item-added', stacks)
    um.on('stack-item-popped', stacks)
    undoManager.current = um
    stacks()
    return () => {
      window.cancelAnimationFrame(frame)
      doc.off('update', onUpdate)
      um.destroy()
      undoManager.current = null
    }
  }, [doc])

  // The session's sign of life (the page list shows someone is editing), kept while the editor is open.
  useEffect(() => {
    void checkOutPage(page.summary.id).catch(() => undefined)
    const beat = window.setInterval(() => void checkOutPage(page.summary.id).catch(() => undefined), 60_000)
    return () => window.clearInterval(beat)
  }, [page.summary.id])

  // The others see what I have selected.
  useEffect(() => select(selection?.kind === 'webPart' || selection?.kind === 'section' ? selection.id : null), [selection, select])

  const undo = () => undoManager.current?.undo()
  const redo = () => undoManager.current?.redo()

  const save = useCallback(async () => {
    if (!session) return false
    setStatus('saving')
    setDirty(false)
    try {
      const saved = await autosavePage(page.summary.id, {
        title: titleOf(session.doc).toString(),
        content: toContent(session.doc),
        liveEpoch: session.epoch,
        liveSeq: session.applied(),
      })
      // Markdown is rendered by the server: its HTML goes into the shared document (outside anyone's undo history).
      const html = new Map<string, unknown>()
      saved.sections.forEach((s) => s.columns.forEach((c) => c.webParts.forEach((w) => w.type === 'markdown' && html.set(w.id, w.props.html))))
      if (html.size > 0) applyServerHtml(session.doc, html)
      setStatus('saved')
      return true
    } catch (e) {
      setDirty(true)
      setStatus('error')
      message.error(getApiErrorMessage(e))
      return false
    }
  }, [page.summary.id, message, session])

  // Auto-save a moment after my last change (spec 6.2.4 "tự lưu bản nháp").
  useEffect(() => {
    if (!dirty || !session) return
    const handle = window.setTimeout(() => void save(), 2500)
    return () => window.clearTimeout(handle)
  }, [dirty, content, title, save, session])

  const finish = async (action: 'draft' | 'publish' | 'discard') => {
    if (action !== 'discard') {
      await flush()
      if (dirty && !(await save())) return
    }
    try {
      if (action === 'draft') await saveDraft(page.summary.id)
      else if (action === 'discard') await discardPage(page.summary.id)
      else {
        const r = await publishPage(page.summary.id, { comment: comment || undefined, scheduledAt: schedule ? schedule.toISOString() : undefined })
        message.success(t(`pages.editor.published.${r.status}`))
      }
      await qc.invalidateQueries({ queryKey: pageKeys.all })
      onExit()
    } catch (e) {
      message.error(getApiErrorMessage(e))
    }
  }

  const exit = async () => {
    await flush()
    if (!dirty) {
      // Others may still be editing: only my sign of life goes.
      if (people.length === 0) void releasePage(page.summary.id).catch(() => undefined)
      onExit()
      return
    }
    modal.confirm({
      title: t('pages.editor.leaveTitle'),
      content: t('pages.editor.leaveHint'),
      okText: t('pages.editor.saveDraft'),
      cancelText: t('common.cancel'),
      onOk: () => finish('draft'),
    })
  }

  // ------------------------------------------------------------------ structure edits (into the shared document, by id)
  const sections = content.sections
  const addSection = (at: number, layout: SectionLayout) => {
    if (!doc) return
    const s: PageSection = { id: newId(), layout, background: { kind: 'none' }, columns: Array.from({ length: COLUMN_COUNT[layout] }, () => ({ webParts: [] })) }
    live.addSection(doc, at, s)
    setSelection({ kind: 'section', id: s.id })
  }
  const updateSection = (id: string, patch: Partial<PageSection>) => doc && live.updateSection(doc, id, patch)
  const moveSection = (index: number, delta: number) => {
    const s = sections[index]
    if (doc && s) live.moveSection(doc, s.id, delta, newId)
  }
  const insertWebPart = (s: number, c: number, at: number, type: string) => {
    const section = sections[s]
    if (!doc || !section) return
    const def = webParts[type]!
    const wp: WebPart = { id: newId(), type, props: def.defaults(), ...(section.layout === 'flexible' ? { grid: freePlace(section.columns[0]!.webParts) } : {}) }
    live.insertWebPart(doc, section.id, c, at, wp)
    setSelection({ kind: 'webPart', id: wp.id })
    focusWebPart(wp.id, false)
  }
  const updateWebPart = (id: string, patch: Partial<WebPart>) => doc && live.updateWebPart(doc, id, patch)
  const moveWebPart = (id: string, dir: 'up' | 'down' | 'left' | 'right') => doc && live.moveWebPart(doc, id, dir)
  const duplicate = (id: string) => doc && live.duplicateWebPart(doc, id, newId())
  const remove = (id: string) => {
    if (doc) live.removeWebPart(doc, id)
    setSelection(null)
  }
  // The field shows what was typed at once (the document is re-read only on the next frame: a controlled input would lose keys).
  const setTitle = (next: string) => {
    setTitleState(next)
    if (doc) live.setTitle(doc, next)
  }
  const setTitleArea = (area: PageContent['titleArea']) => doc && live.setTitleArea(doc, area)
  // Who else has a section or web part selected (outlined in their colour).
  const othersOn = useMemo(() => {
    const m = new Map<string, LivePerson>()
    people.forEach((p) => p.selection && !m.has(p.selection) && m.set(p.selection, p))
    return m
  }, [people])
  const otherMark = (id: string) => {
    const p = othersOn.get(id)
    return p ? { style: { outline: `2px solid ${p.color}`, outlineOffset: 2 }, label: <span className="bs-live-tag" style={{ background: p.color }}>{p.name}</span> } : null
  }

  // Keyboard (spec 8): Alt+↑/↓/←/→ moves the selected web part (Alt+Shift: its size in a flexible section) or section; Ctrl+Z / Ctrl+Y.
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const target = e.target as HTMLElement
    const typing = target.isContentEditable || ['INPUT', 'TEXTAREA'].includes(target.tagName)
    if ((e.ctrlKey || e.metaKey) && !typing && e.key.toLowerCase() === 'z') {
      e.preventDefault()
      undo()
    }
    if ((e.ctrlKey || e.metaKey) && !typing && e.key.toLowerCase() === 'y') {
      e.preventDefault()
      redo()
    }
    if (!e.altKey || !selection) return
    const dirs: Record<string, 'up' | 'down' | 'left' | 'right'> = { ArrowUp: 'up', ArrowDown: 'down', ArrowLeft: 'left', ArrowRight: 'right' }
    const dir = dirs[e.key]
    if (!dir) return
    e.preventDefault()
    if (selection.kind === 'webPart' && !e.shiftKey) moveWebPart(selection.id, dir)
    if (selection.kind === 'webPart' && e.shiftKey)
      placeSelected((g) => ({ w: g.w + (dir === 'left' ? -1 : dir === 'right' ? 1 : 0), h: g.h + (dir === 'up' ? -1 : dir === 'down' ? 1 : 0) }))
    if (selection.kind === 'section' && (dir === 'up' || dir === 'down')) moveSection(sections.findIndex((s) => s.id === selection.id), dir === 'up' ? -1 : 1)
  }

  const selectedWp = selection?.kind === 'webPart' ? (() => { const at = locate(content, selection.id); return at ? content.sections[at.s]!.columns[at.c]!.webParts[at.i]! : null })() : null
  // Its place, when it stands in a flexible section.
  const selectedPlace = selectedWp && placeOf(content, selectedWp.id)
  // From the document itself: the screen follows a frame later, and a second key pressed before that would undo the first.
  const placeSelected = (change: Partial<GridBox> | ((now: GridBox) => Partial<GridBox>)) => {
    const now = doc && selectedWp && placeOf(live.toContent(doc), selectedWp.id)
    if (!now) return
    const next = { ...now, ...(typeof change === 'function' ? change(now) : change) }
    live.placeWebPart(doc, selectedWp.id, fit({ ...next, w: Math.min(next.w, GRID_COLUMNS - next.x) }))
  }
  const selectedSection = selection?.kind === 'section' ? sections.find((s) => s.id === selection.id) : undefined
  const issues = useMemo(() => (checking ? checkAccessibility(content, title) : []), [checking, content, title])
  const prepared = useMemo(() => withAnchors(content), [content])
  const env = { site, page, media: page.media, editing: true, headings: prepared.headings }
  const ta = content.titleArea

  if (liveError)
    return (
      <Space orientation="vertical" style={{ width: '100%' }}>
        <Alert type="warning" showIcon title={t('pages.live.failed')} description={getApiErrorMessage(liveError)} />
        <Button onClick={onExit} icon={<ArrowLeftOutlined />}>
          {t('pages.editor.back')}
        </Button>
      </Space>
    )
  if (!session) return <Spin style={{ display: 'block', margin: '48px auto' }} description={t('pages.live.joining')}><div /></Spin>

  const webPartBox = (wp: WebPart, section: PageSection) => {
    const def = webParts[wp.type]
    const selected = selection?.kind === 'webPart' && selection.id === wp.id
    return (
      <div
        className={`bs-webpart bs-editable ${selected ? 'bs-selected' : ''}`}
        tabIndex={0}
        role="group"
        data-wp-id={wp.id}
        aria-label={def ? t(def.label) : wp.type}
        onFocus={() => !quietFocus.current && setSelection({ kind: 'webPart', id: wp.id })}
        onClick={(e) => (e.stopPropagation(), setSelection({ kind: 'webPart', id: wp.id }))}
        style={otherMark(wp.id)?.style}
      >
        {otherMark(wp.id)?.label}
        {selected && (
          <div className="bs-webpart-toolbar">
            <Button
              size="small"
              icon={<SettingOutlined />}
              aria-label={t('pages.editor.properties')}
              onClick={() => {
                setSelection({ kind: 'webPart', id: wp.id })
                focusPane()
              }}
            />
            <Button size="small" icon={<ArrowUpOutlined />} aria-label={t('sites.nav.moveUp')} onClick={() => moveWebPart(wp.id, 'up')} />
            <Button size="small" icon={<ArrowDownOutlined />} aria-label={t('sites.nav.moveDown')} onClick={() => moveWebPart(wp.id, 'down')} />
            {(section.columns.length > 1 || section.layout === 'flexible') && (
              <>
                <Button size="small" icon={<ArrowLeftOutlined />} aria-label={t('pages.editor.moveLeft')} onClick={() => moveWebPart(wp.id, 'left')} />
                <Button size="small" icon={<ArrowRightOutlined />} aria-label={t('pages.editor.moveRight')} onClick={() => moveWebPart(wp.id, 'right')} />
              </>
            )}
            <Button size="small" icon={<CopyOutlined />} aria-label={t('pages.editor.duplicate')} onClick={() => duplicate(wp.id)} />
            <Button size="small" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} onClick={() => remove(wp.id)} />
          </div>
        )}
        {def?.inline ? (
          <RichTextEditor html={String(wp.props.html ?? '')} label={t(def.label)}
            live={(() => { const fragment = bodyOf(session.doc, wp.id); return fragment ? { fragment, awareness: session.awareness, user: session.me } : undefined })()} />
        ) : (
          <WebPartView wp={wp} />
        )}
      </div>
    )
  }

  return (
    <WebPartEnvContext.Provider value={env}>
      <div className="bs-editor" onKeyDown={onKeyDown}>
        <div className="bs-editor-bar" role="toolbar" aria-label={t('pages.editor.toolbar')}>
          <Space wrap>
            <Button icon={<ArrowLeftOutlined />} onClick={() => void exit()}>
              {t('pages.editor.close')}
            </Button>
            <Tooltip title={t('pages.editor.undo')}>
              <Button icon={<UndoOutlined />} disabled={!canUndo} onClick={undo} aria-label={t('pages.editor.undo')} />
            </Tooltip>
            <Tooltip title={t('pages.editor.redo')}>
              <Button icon={<RedoOutlined />} disabled={!canRedo} onClick={redo} aria-label={t('pages.editor.redo')} />
            </Tooltip>
            <Typography.Text type={status === 'error' ? 'danger' : 'secondary'} aria-live="polite">
              {/* idle shows nothing: i18next returns the key for an empty string */}
              {dirty && status !== 'saving' ? t('pages.editor.status.dirty') : status === 'idle' ? null : t(`pages.editor.status.${status}`)}
            </Typography.Text>
            {people.length > 0 && (
              <Space size={4} aria-label={t('pages.live.together', { names: people.map((p) => p.name).join(', ') })} role="status">
                <Typography.Text type="secondary">{t('pages.live.with')}</Typography.Text>
                <Avatar.Group max={{ count: 5 }} size="small">
                  {people.map((p) => (
                    <Tooltip key={p.clientId} title={p.name}>
                      <Avatar size="small" style={{ background: p.color }} aria-hidden>
                        {p.name.trim().split(/\s+/).pop()?.[0]?.toUpperCase() ?? '?'}
                      </Avatar>
                    </Tooltip>
                  ))}
                </Avatar.Group>
              </Space>
            )}
          </Space>
          <Space wrap>
            <Button icon={<DesktopOutlined />} onClick={() => setPreview('desktop')}>
              {t('pages.editor.previewDesktop')}
            </Button>
            <Button icon={<TabletOutlined />} onClick={() => setPreview('tablet')}>
              {t('pages.editor.previewTablet')}
            </Button>
            <Button icon={<MobileOutlined />} onClick={() => setPreview('mobile')}>
              {t('pages.editor.previewMobile')}
            </Button>
            <Button icon={<EyeOutlined />} onClick={() => setChecking(true)}>
              {t('pages.editor.a11y')}
            </Button>
            <Button onClick={() => modal.confirm({ title: t('pages.editor.discardTitle'), content: people.length > 0 ? t('pages.live.discardOthers') : undefined, okButtonProps: { danger: true }, onOk: () => finish('discard') })}>
              {t('pages.editor.discard')}
            </Button>
            <Button onClick={() => void finish('draft')}>{t('pages.editor.saveDraft')}</Button>
            <Popover
              open={publishing}
              onOpenChange={setPublishing}
              trigger="click"
              content={
                <Space direction="vertical" style={{ width: 280 }}>
                  <Typography.Text>{t('pages.editor.schedule')}</Typography.Text>
                  <DatePicker showTime value={schedule} onChange={setSchedule} style={{ width: '100%' }} placeholder={t('pages.editor.scheduleAt')} disabledDate={(d) => d.isBefore(new Date(), 'day')} />
                  <Input.TextArea rows={2} placeholder={t('pages.editor.comment')} value={comment} onChange={(e) => setComment(e.target.value)} maxLength={1000} />
                  <Button type="primary" block onClick={() => void finish('publish')}>
                    {schedule ? t('pages.editor.schedulePublish') : page.summary.status === 'published' ? t('pages.editor.republish') : t('pages.editor.publish')}
                  </Button>
                </Space>
              }
            >
              <Button type="primary">{page.summary.status === 'published' ? t('pages.editor.republish') : t('pages.editor.publish')}</Button>
            </Popover>
          </Space>
        </div>

        <div className="bs-editor-canvas">
          <div className={`bs-editable ${selection?.kind === 'title' ? 'bs-selected' : ''}`} onClick={() => setSelection({ kind: 'title' })}>
            {ta ? (
              <TitleAreaView
                area={ta}
                page={page}
                title={title}
                editTitle={
                  <Input.TextArea
                    autoSize
                    variant="borderless"
                    className="bs-page-title bs-title-input"
                    value={title}
                    maxLength={255}
                    aria-label={t('pages.editor.title')}
                    onChange={(e) => setTitle(e.target.value.replace(/\n/g, ''))}
                  />
                }
              />
            ) : (
              <AddonInput value={title} maxLength={255} onChange={(e) => setTitle(e.target.value)} aria-label={t('pages.editor.title')} addonBefore={t('pages.editor.title')} />
            )}
          </div>
          <SectionInsert onAdd={(l) => addSection(0, l)} />
          {sections.map((section, si) => (
            <div key={section.id}>
              <div
                className={`bs-section bs-editable ${section.background?.kind && section.background.kind !== 'none' ? `bs-bg-${section.background.kind}` : ''} ${selection?.kind === 'section' && selection.id === section.id ? 'bs-selected' : ''}`}
                role="group"
                aria-label={t('pages.editor.section', { n: si + 1 })}
                style={otherMark(section.id)?.style}
              >
                {otherMark(section.id)?.label}
                <div className="bs-section-toolbar">
                  <Button size="small" icon={<SettingOutlined />} onClick={() => setSelection({ kind: 'section', id: section.id })} aria-label={t('pages.editor.sectionSettings')} />
                  <Select<SectionLayout> size="small" value={section.layout} style={{ width: 150 }} onChange={(l) => doc && live.relayoutSection(doc, section.id, l)}
                    options={LAYOUTS.map((l) => ({ value: l, label: t(`pages.layouts.${l}`) }))} aria-label={t('pages.editor.layout')} />
                  <Button size="small" icon={<ArrowUpOutlined />} disabled={si === 0} onClick={() => moveSection(si, -1)} aria-label={t('sites.nav.moveUp')} />
                  <Button size="small" icon={<ArrowDownOutlined />} disabled={si === sections.length - 1} onClick={() => moveSection(si, 1)} aria-label={t('sites.nav.moveDown')} />
                  <Button size="small" icon={<CopyOutlined />} aria-label={t('pages.editor.duplicate')}
                    onClick={() => doc && live.duplicateSection(doc, section.id, newId)} />
                  <Button size="small" danger icon={<DeleteOutlined />} onClick={() => doc && live.removeSection(doc, section.id)} aria-label={t('common.delete')} />
                  {section.vertical && <Tag color="blue">{t('pages.editor.vertical')}</Tag>}
                  {section.audiences && section.audiences.length > 0 && <Tag>{t('pages.editor.audienced')}</Tag>}
                </div>
                {section.collapsible?.enabled && <Typography.Title level={4}>{section.collapsible.title || t('pages.editor.collapsibleTitle')}</Typography.Title>}
                {section.layout === 'flexible' ? (
                  <div className="bs-column-edit">
                    <InsertButton fullWidth={false} onPick={(k) => insertWebPart(si, 0, Infinity, k)} label={t('pages.editor.addWebPart')} />
                    {section.columns[0]!.webParts.length === 0 && <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('pages.editor.emptyColumn')} />}
                    <FlexCanvas webParts={section.columns[0]!.webParts} onPlace={(id, grid) => doc && live.placeWebPart(doc, id, grid)}>
                      {(wp) => webPartBox(wp, section)}
                    </FlexCanvas>
                  </div>
                ) : (
                <div className="bs-section-grid" style={{ gridTemplateColumns: SECTION_COLUMNS[section.layout] }}>
                  {section.columns.map((col, ci) => (
                    <div key={ci} className="bs-column bs-column-edit">
                      <InsertButton fullWidth={section.layout === 'fullWidth'} onPick={(k) => insertWebPart(si, ci, 0, k)} label={t('pages.editor.addWebPart')} />
                      {col.webParts.length === 0 && <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('pages.editor.emptyColumn')} />}
                      {col.webParts.map((wp, wi) => {
                        return (
                          <div key={wp.id}>
                            {webPartBox(wp, section)}
                            <InsertButton fullWidth={section.layout === 'fullWidth'} onPick={(k) => insertWebPart(si, ci, wi + 1, k)} label={t('pages.editor.addWebPart')} />
                          </div>
                        )
                      })}
                    </div>
                  ))}
                </div>
                )}
              </div>
              <SectionInsert onAdd={(l) => addSection(si + 1, l)} />
            </div>
          ))}
        </div>

        <Drawer
          open={!!selection && selection.kind !== null}
          mask={false}
          size={360}
          // Non-modal pane: it must not pull focus away from the canvas (tabbing onto a web part opens it).
          autoFocus={false}
          onClose={() => {
            const wpId = selection?.kind === 'webPart' ? selection.id : null
            setSelection(null)
            if (wpId) focusWebPart(wpId, true)
          }}
          title={selectedWp ? t(webParts[selectedWp.type]?.label ?? '') : selectedSection ? t('pages.editor.sectionSettings') : t('pages.editor.titleArea')}
          rootClassName="bs-pane"
        >
          {selectedWp && (
            <Space orientation="vertical" style={{ width: '100%' }} size={16}>
              <PropertyPane fields={webParts[selectedWp.type]?.fields ?? []} props={selectedWp.props} onChange={(props) => updateWebPart(selectedWp.id, { props })} />
              {selectedPlace && (
                <div>
                  <Typography.Text strong>{t('pages.flex.place')}</Typography.Text>
                  <PropertyPane
                    fields={[
                      { key: 'column', label: 'pages.flex.column', kind: 'number', min: 1, max: GRID_COLUMNS },
                      { key: 'row', label: 'pages.flex.row', kind: 'number', min: 1, max: 1000 },
                      { key: 'w', label: 'pages.flex.width', kind: 'number', min: 1, max: GRID_COLUMNS },
                      { key: 'h', label: 'pages.flex.height', kind: 'number', min: 1, max: 200 },
                    ]}
                    props={{ column: selectedPlace.x + 1, row: selectedPlace.y + 1, w: selectedPlace.w, h: selectedPlace.h }}
                    onChange={(p) => {
                      const n = (k: string, now: number) => (typeof p[k] === 'number' ? (p[k] as number) : now)
                      placeSelected({ x: n('column', selectedPlace.x + 1) - 1, y: n('row', selectedPlace.y + 1) - 1, w: n('w', selectedPlace.w), h: n('h', selectedPlace.h) })
                    }}
                  />
                </div>
              )}
              <div>
                <Typography.Text strong>{t('sites.nav.audiences')}</Typography.Text>
                <AudiencePicker value={selectedWp.audiences ?? []} onChange={(a) => updateWebPart(selectedWp.id, { audiences: a })} />
              </div>
            </Space>
          )}
          {selectedSection && (
            <Space orientation="vertical" style={{ width: '100%' }}>
              <Typography.Text strong>{t('pages.editor.background')}</Typography.Text>
              <Select value={selectedSection.background?.kind ?? 'none'} style={{ width: '100%' }}
                onChange={(kind: 'none' | 'neutral' | 'soft' | 'strong') => updateSection(selectedSection.id, { background: { kind } })}
                options={['none', 'neutral', 'soft', 'strong'].map((k) => ({ value: k, label: t(`sites.look.backgrounds.${k}`) }))} />
              <Checkbox checked={!!selectedSection.vertical} disabled={selectedSection.layout !== 'one' || (sections.some((s) => s.vertical && s.id !== selectedSection.id))}
                onChange={(e) => updateSection(selectedSection.id, { vertical: e.target.checked })}>
                {t('pages.editor.verticalSection')}
              </Checkbox>
              <Checkbox checked={!!selectedSection.collapsible?.enabled}
                onChange={(e) => updateSection(selectedSection.id, { collapsible: { ...(selectedSection.collapsible ?? {}), enabled: e.target.checked, expanded: true } })}>
                {t('pages.editor.collapsible')}
              </Checkbox>
              {selectedSection.collapsible?.enabled && (
                <>
                  <Input placeholder={t('pages.editor.collapsibleTitle')} value={selectedSection.collapsible.title ?? ''} maxLength={255}
                    onChange={(e) => updateSection(selectedSection.id, { collapsible: { ...selectedSection.collapsible!, title: e.target.value } })} />
                  <Checkbox checked={selectedSection.collapsible.expanded !== false}
                    onChange={(e) => updateSection(selectedSection.id, { collapsible: { ...selectedSection.collapsible!, expanded: e.target.checked } })}>
                    {t('pages.editor.expandedByDefault')}
                  </Checkbox>
                </>
              )}
              <Typography.Text strong>{t('sites.nav.audiences')}</Typography.Text>
              <AudiencePicker value={selectedSection.audiences ?? []} onChange={(a) => updateSection(selectedSection.id, { audiences: a })} />
            </Space>
          )}
          {selection?.kind === 'title' && (
            <Space orientation="vertical" style={{ width: '100%' }}>
              <Checkbox checked={!!ta && !ta.hidden}
                onChange={(e) => setTitleArea(e.target.checked ? { ...(ta ?? { style: 'plain' }), hidden: false } : { ...(ta ?? { style: 'plain' }), hidden: true })}>
                {t('pages.editor.showTitleArea')}
              </Checkbox>
              {ta && (
                <>
                  <Select value={ta.style} style={{ width: '100%' }} onChange={(style) => setTitleArea({ ...ta, style })}
                    options={(['image', 'plain', 'colorBlock', 'overlap'] as const).map((s) => ({ value: s, label: t(`pages.titleStyles.${s}`) }))} aria-label={t('pages.editor.titleStyle')} />
                  <PropertyPane
                    fields={[
                      { key: 'imageFileId', label: 'pages.pane.image', kind: 'image' },
                      { key: 'focalX', label: 'pages.pane.focalX', kind: 'number', min: 0, max: 100 },
                      { key: 'focalY', label: 'pages.pane.focalY', kind: 'number', min: 0, max: 100 },
                      { key: 'alignment', label: 'pages.pane.alignment', kind: 'select', options: ['left', 'center'] },
                      { key: 'showAuthor', label: 'pages.editor.showAuthor', kind: 'switch' },
                      { key: 'authorName', label: 'pages.editor.authorName', kind: 'text', max: 255 },
                      { key: 'showPublishedDate', label: 'pages.editor.showDate', kind: 'switch' },
                      { key: 'showTopicHeader', label: 'pages.editor.showTopic', kind: 'switch' },
                      { key: 'topicHeader', label: 'pages.editor.topic', kind: 'text', max: 40 },
                    ]}
                    props={ta as unknown as Record<string, unknown>}
                    onChange={(p) => setTitleArea(p as unknown as typeof ta)}
                  />
                </>
              )}
            </Space>
          )}
        </Drawer>

        <Drawer open={checking} onClose={() => setChecking(false)} title={t('pages.editor.a11y')} size={380}>
          {issues.length === 0 ? (
            <Alert type="success" showIcon title={t('pages.a11y.none')} />
          ) : (
            <SimpleList
              dataSource={issues}
              renderItem={(i) => (
                <SimpleList.Item
                  actions={i.webPartId ? [<Button key="go" size="small" onClick={() => setSelection({ kind: 'webPart', id: i.webPartId! })}>{t('pages.a11y.select')}</Button>] : undefined}
                >
                  {t(i.key, i.params)}
                </SimpleList.Item>
              )}
            />
          )}
        </Drawer>

        <Modal open={!!preview} onCancel={() => setPreview(null)} footer={null} width={preview === 'mobile' ? 420 : preview === 'tablet' ? 840 : 1200}
          title={t(preview === 'mobile' ? 'pages.editor.previewMobile' : preview === 'tablet' ? 'pages.editor.previewTablet' : 'pages.editor.previewDesktop')}>
          <div className={preview === 'mobile' ? 'bs-preview-mobile' : preview === 'tablet' ? 'bs-preview-tablet' : undefined}>
            <PageRenderer site={site} page={page} content={content} title={title} />
          </div>
        </Modal>
      </div>
    </WebPartEnvContext.Provider>
  )
}

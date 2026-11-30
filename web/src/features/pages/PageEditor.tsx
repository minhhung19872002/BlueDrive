import { useCallback, useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import { Alert, App, Button, Checkbox, DatePicker, Drawer, Empty, Input, List, Modal, Popover, Select, Space, Tag, Tooltip, Typography, type InputRef } from 'antd'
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
  PlusOutlined,
  RedoOutlined,
  SearchOutlined,
  SettingOutlined,
  UndoOutlined,
} from '@ant-design/icons'
import type { Dayjs } from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useQueryClient } from '@tanstack/react-query'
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
  type PageContent,
  type PageSection,
  type SectionLayout,
  type WebPart,
} from '@/api/pages'
import type { Site } from '@/api/sites'
import { checkAccessibility } from './accessibility'
import PageRenderer, { TitleAreaView, WebPartView } from './PageRenderer'
import { SECTION_COLUMNS, withAnchors } from './pageLayout'
import RichTextEditor from './RichTextEditor'
import { WebPartEnvContext } from './webparts/context'
import { AudiencePicker, PropertyPane } from './webparts/panes'
import { webParts, WEB_PART_GROUPS } from './webparts/registry'

const newId = () => Math.random().toString(36).slice(2, 14)
const LAYOUTS: SectionLayout[] = ['one', 'two', 'three', 'oneThirdLeft', 'oneThirdRight', 'fullWidth']
const COLUMN_COUNT: Record<SectionLayout, number> = { one: 1, two: 2, three: 3, oneThirdLeft: 2, oneThirdRight: 2, fullWidth: 1 }
const FULL_WIDTH_TYPES = ['hero', 'image', 'imageGallery', 'banner', 'embed', 'spacer', 'divider', 'text', 'callToAction']
const clone = <T,>(v: T): T => JSON.parse(JSON.stringify(v)) as T

type Selection = { kind: 'webPart'; id: string } | { kind: 'section'; id: string } | { kind: 'title' } | null

/** Changes a section's layout, keeping every web part (extra columns fold into the last kept one). */
function relayout(section: PageSection, layout: SectionLayout): PageSection {
  const n = COLUMN_COUNT[layout]
  const columns = Array.from({ length: n }, (_, i) => ({ webParts: [...(section.columns[i]?.webParts ?? [])] }))
  section.columns.slice(n).forEach((c) => columns[n - 1]!.webParts.push(...c.webParts))
  return { ...section, layout, columns }
}

function locate(content: PageContent, id: string) {
  for (let s = 0; s < content.sections.length; s++)
    for (let c = 0; c < content.sections[s]!.columns.length; c++) {
      const i = content.sections[s]!.columns[c]!.webParts.findIndex((w) => w.id === id)
      if (i >= 0) return { s, c, i }
    }
  return null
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

/** Page editing (S-204, S-205, S-206): lock, auto-save, undo / redo, sections and web parts, property pane, preview, accessibility check, publish. */
export default function PageEditor({ site, page, onExit }: { site: Site; page: Page; onExit: () => void }) {
  const { t } = useTranslation()
  const { message, modal } = App.useApp()
  const qc = useQueryClient()
  const [content, setContent] = useState<PageContent>(() => clone(page.content))
  const [title, setTitle] = useState(page.summary.title)
  const [past, setPast] = useState<PageContent[]>([])
  const [future, setFuture] = useState<PageContent[]>([])
  const [selection, setSelection] = useState<Selection>(null)
  // Keyboard: focus moves to a web part (a new one, or back to it when its pane closes) without the focus reopening the pane.
  const quietFocus = useRef(false)
  const focusWebPart = (id: string, quiet: boolean) =>
    window.requestAnimationFrame(() => {
      const el = document.querySelector<HTMLElement>(`[data-wp-id="${id}"]`)
      if (!el) return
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
  const [lockError, setLockError] = useState<string | null>(null)
  const [preview, setPreview] = useState<'desktop' | 'mobile' | null>(null)
  const [checking, setChecking] = useState(false)
  const [publishing, setPublishing] = useState(false)
  const [schedule, setSchedule] = useState<Dayjs | null>(null)
  const [comment, setComment] = useState('')
  const latest = useRef({ content, title })
  useEffect(() => {
    latest.current = { content, title }
  })

  // The editing lock (decision Z7), refreshed while the editor is open.
  useEffect(() => {
    let alive = true
    checkOutPage(page.summary.id).catch((e: unknown) => alive && setLockError(getApiErrorMessage(e)))
    const beat = window.setInterval(() => void checkOutPage(page.summary.id).catch(() => undefined), 60_000)
    return () => {
      alive = false
      window.clearInterval(beat)
    }
  }, [page.summary.id])

  const change = useCallback((next: PageContent) => {
    setPast((p) => [...p.slice(-49), latest.current.content])
    setFuture([])
    setContent(next)
    setDirty(true)
  }, [])

  const undo = () => {
    const prev = past.at(-1)
    if (!prev) return
    setFuture((f) => [content, ...f])
    setPast((p) => p.slice(0, -1))
    setContent(prev)
    setDirty(true)
  }
  const redo = () => {
    const next = future[0]
    if (!next) return
    setPast((p) => [...p, content])
    setFuture((f) => f.slice(1))
    setContent(next)
    setDirty(true)
  }

  const save = useCallback(async () => {
    setStatus('saving')
    try {
      const saved = await autosavePage(page.summary.id, { title: latest.current.title, content: latest.current.content })
      // Markdown is rendered by the server: take its HTML back without touching what is being typed.
      setContent((cur) => {
        const html = new Map<string, unknown>()
        saved.sections.forEach((s) => s.columns.forEach((c) => c.webParts.forEach((w) => w.type === 'markdown' && html.set(w.id, w.props.html))))
        if (html.size === 0) return cur
        return {
          ...cur,
          sections: cur.sections.map((s) => ({
            ...s,
            columns: s.columns.map((c) => ({ webParts: c.webParts.map((w) => (html.has(w.id) ? { ...w, props: { ...w.props, html: html.get(w.id) } } : w)) })),
          })),
        }
      })
      setDirty(false)
      setStatus('saved')
      return true
    } catch (e) {
      setStatus('error')
      message.error(getApiErrorMessage(e))
      return false
    }
  }, [page.summary.id, message])

  // Auto-save a moment after the last change (spec 6.2.4 "tự lưu bản nháp").
  useEffect(() => {
    if (!dirty || lockError) return
    const handle = window.setTimeout(() => void save(), 2500)
    return () => window.clearTimeout(handle)
  }, [dirty, content, title, save, lockError])

  const finish = async (action: 'draft' | 'publish' | 'discard') => {
    if (action !== 'discard' && dirty && !(await save())) return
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

  const exit = () => {
    if (!dirty) {
      void releasePage(page.summary.id).finally(onExit)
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

  // ------------------------------------------------------------------ structure edits
  const sections = content.sections
  const setSections = (next: PageSection[]) => change({ ...content, sections: next })
  const addSection = (at: number, layout: SectionLayout) => {
    const s: PageSection = { id: newId(), layout, background: { kind: 'none' }, columns: Array.from({ length: COLUMN_COUNT[layout] }, () => ({ webParts: [] })) }
    const next = [...sections]
    next.splice(at, 0, s)
    setSections(next)
    setSelection({ kind: 'section', id: s.id })
  }
  const updateSection = (id: string, patch: Partial<PageSection>) => setSections(sections.map((s) => (s.id === id ? { ...s, ...patch } : s)))
  const moveSection = (index: number, delta: number) => {
    const j = index + delta
    if (j < 0 || j >= sections.length) return
    const next = [...sections]
    const [s] = next.splice(index, 1)
    next.splice(j, 0, s!)
    setSections(next)
  }
  const insertWebPart = (s: number, c: number, at: number, type: string) => {
    const def = webParts[type]!
    const wp: WebPart = { id: newId(), type, props: def.defaults() }
    const next = clone(content)
    next.sections[s]!.columns[c]!.webParts.splice(at, 0, wp)
    change(next)
    setSelection({ kind: 'webPart', id: wp.id })
    focusWebPart(wp.id, false)
  }
  const updateWebPart = (id: string, patch: Partial<WebPart>, record = true) => {
    const next = clone(content)
    const at = locate(next, id)
    if (!at) return
    const col = next.sections[at.s]!.columns[at.c]!.webParts
    col[at.i] = { ...col[at.i]!, ...patch }
    if (record) change(next)
    else {
      setContent(next)
      setDirty(true)
    }
  }
  const moveWebPart = (id: string, dir: 'up' | 'down' | 'left' | 'right') => {
    const next = clone(content)
    const at = locate(next, id)
    if (!at) return
    const sec = next.sections[at.s]!
    const [wp] = sec.columns[at.c]!.webParts.splice(at.i, 1)
    if (dir === 'up' || dir === 'down') {
      const j = at.i + (dir === 'up' ? -1 : 1)
      if (j >= 0 && j <= sec.columns[at.c]!.webParts.length) sec.columns[at.c]!.webParts.splice(j, 0, wp!)
      else if (dir === 'up' && at.s > 0) next.sections[at.s - 1]!.columns.at(-1)!.webParts.push(wp!)
      else if (dir === 'down' && at.s < next.sections.length - 1) next.sections[at.s + 1]!.columns[0]!.webParts.unshift(wp!)
      else sec.columns[at.c]!.webParts.splice(at.i, 0, wp!)
    } else {
      const c = at.c + (dir === 'left' ? -1 : 1)
      if (c >= 0 && c < sec.columns.length) sec.columns[c]!.webParts.push(wp!)
      else sec.columns[at.c]!.webParts.splice(at.i, 0, wp!)
    }
    change(next)
  }
  const duplicate = (id: string) => {
    const next = clone(content)
    const at = locate(next, id)
    if (!at) return
    const col = next.sections[at.s]!.columns[at.c]!.webParts
    col.splice(at.i + 1, 0, { ...clone(col[at.i]!), id: newId() })
    change(next)
  }
  const remove = (id: string) => {
    const next = clone(content)
    const at = locate(next, id)
    if (!at) return
    next.sections[at.s]!.columns[at.c]!.webParts.splice(at.i, 1)
    change(next)
    setSelection(null)
  }

  // Keyboard (spec 8): Alt+↑/↓/←/→ moves the selected web part, Alt+Shift+↑/↓ its section; Ctrl+Z / Ctrl+Y.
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
    if (selection.kind === 'section' && (dir === 'up' || dir === 'down')) moveSection(sections.findIndex((s) => s.id === selection.id), dir === 'up' ? -1 : 1)
  }

  const selectedWp = selection?.kind === 'webPart' ? (() => { const at = locate(content, selection.id); return at ? content.sections[at.s]!.columns[at.c]!.webParts[at.i]! : null })() : null
  const selectedSection = selection?.kind === 'section' ? sections.find((s) => s.id === selection.id) : undefined
  const issues = useMemo(() => (checking ? checkAccessibility(content, title) : []), [checking, content, title])
  const prepared = useMemo(() => withAnchors(content), [content])
  const env = { site, page, media: page.media, editing: true, headings: prepared.headings }
  const ta = content.titleArea

  if (lockError)
    return (
      <Space direction="vertical" style={{ width: '100%' }}>
        <Alert type="warning" showIcon message={t('pages.editor.locked')} description={lockError} />
        <Button onClick={onExit} icon={<ArrowLeftOutlined />}>
          {t('pages.editor.back')}
        </Button>
      </Space>
    )

  return (
    <WebPartEnvContext.Provider value={env}>
      <div className="bs-editor" onKeyDown={onKeyDown}>
        <div className="bs-editor-bar" role="toolbar" aria-label={t('pages.editor.toolbar')}>
          <Space wrap>
            <Button icon={<ArrowLeftOutlined />} onClick={exit}>
              {t('pages.editor.close')}
            </Button>
            <Tooltip title={t('pages.editor.undo')}>
              <Button icon={<UndoOutlined />} disabled={past.length === 0} onClick={undo} aria-label={t('pages.editor.undo')} />
            </Tooltip>
            <Tooltip title={t('pages.editor.redo')}>
              <Button icon={<RedoOutlined />} disabled={future.length === 0} onClick={redo} aria-label={t('pages.editor.redo')} />
            </Tooltip>
            <Typography.Text type={status === 'error' ? 'danger' : 'secondary'} aria-live="polite">
              {t(`pages.editor.status.${dirty && status !== 'saving' ? 'dirty' : status}`)}
            </Typography.Text>
          </Space>
          <Space wrap>
            <Button icon={<DesktopOutlined />} onClick={() => setPreview('desktop')}>
              {t('pages.editor.previewDesktop')}
            </Button>
            <Button icon={<MobileOutlined />} onClick={() => setPreview('mobile')}>
              {t('pages.editor.previewMobile')}
            </Button>
            <Button icon={<EyeOutlined />} onClick={() => setChecking(true)}>
              {t('pages.editor.a11y')}
            </Button>
            <Button onClick={() => modal.confirm({ title: t('pages.editor.discardTitle'), okButtonProps: { danger: true }, onOk: () => finish('discard') })}>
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
                    onChange={(e) => (setTitle(e.target.value.replace(/\n/g, '')), setDirty(true))}
                  />
                }
              />
            ) : (
              <Input value={title} maxLength={255} onChange={(e) => (setTitle(e.target.value), setDirty(true))} aria-label={t('pages.editor.title')} addonBefore={t('pages.editor.title')} />
            )}
          </div>
          <SectionInsert onAdd={(l) => addSection(0, l)} />
          {sections.map((section, si) => (
            <div key={section.id}>
              <div
                className={`bs-section bs-editable ${section.background?.kind && section.background.kind !== 'none' ? `bs-bg-${section.background.kind}` : ''} ${selection?.kind === 'section' && selection.id === section.id ? 'bs-selected' : ''}`}
                role="group"
                aria-label={t('pages.editor.section', { n: si + 1 })}
              >
                <div className="bs-section-toolbar">
                  <Button size="small" icon={<SettingOutlined />} onClick={() => setSelection({ kind: 'section', id: section.id })} aria-label={t('pages.editor.sectionSettings')} />
                  <Select<SectionLayout> size="small" value={section.layout} style={{ width: 150 }} onChange={(l) => setSections(sections.map((s) => (s.id === section.id ? relayout(s, l) : s)))}
                    options={LAYOUTS.map((l) => ({ value: l, label: t(`pages.layouts.${l}`) }))} aria-label={t('pages.editor.layout')} />
                  <Button size="small" icon={<ArrowUpOutlined />} disabled={si === 0} onClick={() => moveSection(si, -1)} aria-label={t('sites.nav.moveUp')} />
                  <Button size="small" icon={<ArrowDownOutlined />} disabled={si === sections.length - 1} onClick={() => moveSection(si, 1)} aria-label={t('sites.nav.moveDown')} />
                  <Button size="small" icon={<CopyOutlined />} aria-label={t('pages.editor.duplicate')}
                    onClick={() => { const copy = clone(section); copy.id = newId(); copy.vertical = false; copy.columns.forEach((c) => c.webParts.forEach((w) => (w.id = newId()))); const next = [...sections]; next.splice(si + 1, 0, copy); setSections(next) }} />
                  <Button size="small" danger icon={<DeleteOutlined />} onClick={() => setSections(sections.filter((s) => s.id !== section.id))} aria-label={t('common.delete')} />
                  {section.vertical && <Tag color="blue">{t('pages.editor.vertical')}</Tag>}
                  {section.audiences && section.audiences.length > 0 && <Tag>{t('pages.editor.audienced')}</Tag>}
                </div>
                {section.collapsible?.enabled && <Typography.Title level={4}>{section.collapsible.title || t('pages.editor.collapsibleTitle')}</Typography.Title>}
                <div className="bs-section-grid" style={{ gridTemplateColumns: SECTION_COLUMNS[section.layout] }}>
                  {section.columns.map((col, ci) => (
                    <div key={ci} className="bs-column bs-column-edit">
                      <InsertButton fullWidth={section.layout === 'fullWidth'} onPick={(k) => insertWebPart(si, ci, 0, k)} label={t('pages.editor.addWebPart')} />
                      {col.webParts.length === 0 && <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('pages.editor.emptyColumn')} />}
                      {col.webParts.map((wp, wi) => {
                        const def = webParts[wp.type]
                        const selected = selection?.kind === 'webPart' && selection.id === wp.id
                        return (
                          <div key={wp.id}>
                            <div
                              className={`bs-webpart bs-editable ${selected ? 'bs-selected' : ''}`}
                              tabIndex={0}
                              role="group"
                              data-wp-id={wp.id}
                              aria-label={def ? t(def.label) : wp.type}
                              onFocus={() => !quietFocus.current && setSelection({ kind: 'webPart', id: wp.id })}
                              onClick={(e) => (e.stopPropagation(), setSelection({ kind: 'webPart', id: wp.id }))}
                            >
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
                                  {section.columns.length > 1 && (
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
                                <RichTextEditor html={String(wp.props.html ?? '')} label={t(def.label)} onChange={(html) => updateWebPart(wp.id, { props: { ...wp.props, html } }, false)} />
                              ) : (
                                <WebPartView wp={wp} />
                              )}
                            </div>
                            <InsertButton fullWidth={section.layout === 'fullWidth'} onPick={(k) => insertWebPart(si, ci, wi + 1, k)} label={t('pages.editor.addWebPart')} />
                          </div>
                        )
                      })}
                    </div>
                  ))}
                </div>
              </div>
              <SectionInsert onAdd={(l) => addSection(si + 1, l)} />
            </div>
          ))}
        </div>

        <Drawer
          open={!!selection && selection.kind !== null}
          mask={false}
          width={360}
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
            <Space direction="vertical" style={{ width: '100%' }} size={16}>
              <PropertyPane fields={webParts[selectedWp.type]?.fields ?? []} props={selectedWp.props} onChange={(props) => updateWebPart(selectedWp.id, { props })} />
              <div>
                <Typography.Text strong>{t('sites.nav.audiences')}</Typography.Text>
                <AudiencePicker value={selectedWp.audiences ?? []} onChange={(a) => updateWebPart(selectedWp.id, { audiences: a })} />
              </div>
            </Space>
          )}
          {selectedSection && (
            <Space direction="vertical" style={{ width: '100%' }}>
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
            <Space direction="vertical" style={{ width: '100%' }}>
              <Checkbox checked={!!ta && !ta.hidden}
                onChange={(e) => change({ ...content, titleArea: e.target.checked ? { ...(ta ?? { style: 'plain' }), hidden: false } : { ...(ta ?? { style: 'plain' }), hidden: true } })}>
                {t('pages.editor.showTitleArea')}
              </Checkbox>
              {ta && (
                <>
                  <Select value={ta.style} style={{ width: '100%' }} onChange={(style) => change({ ...content, titleArea: { ...ta, style } })}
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
                    onChange={(p) => change({ ...content, titleArea: p as unknown as typeof ta })}
                  />
                </>
              )}
            </Space>
          )}
        </Drawer>

        <Drawer open={checking} onClose={() => setChecking(false)} title={t('pages.editor.a11y')} width={380}>
          {issues.length === 0 ? (
            <Alert type="success" showIcon message={t('pages.a11y.none')} />
          ) : (
            <List
              dataSource={issues}
              renderItem={(i) => (
                <List.Item
                  actions={i.webPartId ? [<Button key="go" size="small" onClick={() => setSelection({ kind: 'webPart', id: i.webPartId! })}>{t('pages.a11y.select')}</Button>] : undefined}
                >
                  {t(i.key, i.params)}
                </List.Item>
              )}
            />
          )}
        </Drawer>

        <Modal open={!!preview} onCancel={() => setPreview(null)} footer={null} width={preview === 'mobile' ? 420 : 1200} title={t(preview === 'mobile' ? 'pages.editor.previewMobile' : 'pages.editor.previewDesktop')}>
          <div className={preview === 'mobile' ? 'bs-preview-mobile' : undefined}>
            <PageRenderer site={site} page={page} content={content} title={title} />
          </div>
        </Modal>
      </div>
    </WebPartEnvContext.Provider>
  )
}

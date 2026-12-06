import { useEffect, type ReactNode } from 'react'
import { Button, Divider, Dropdown, Input, Popover, Space, Tooltip } from 'antd'
import {
  AlignCenterOutlined,
  AlignLeftOutlined,
  AlignRightOutlined,
  BoldOutlined,
  FontColorsOutlined,
  ItalicOutlined,
  LinkOutlined,
  OrderedListOutlined,
  StrikethroughOutlined,
  TableOutlined,
  UnderlineOutlined,
  UnorderedListOutlined,
} from '@ant-design/icons'
import { EditorContent, useEditor } from '@tiptap/react'
import Collaboration from '@tiptap/extension-collaboration'
import CollaborationCaret from '@tiptap/extension-collaboration-caret'
import type * as Y from 'yjs'
import type { Awareness } from 'y-protocols/awareness'
import { useTranslation } from 'react-i18next'
import { textExtensions } from './richText'

/** Theme colour tokens offered for text (spec 6.3: "màu theo chủ đề"); stored as CSS variables, so a theme change recolours the page. */
const THEME_COLORS = ['var(--site-primary)', 'var(--site-accent)', 'var(--site-text)', 'var(--site-link)']

interface Props {
  html?: string
  onChange?: (html: string) => void
  label: string
  /** Live editing session (Phase 11): the text is the shared document's, merged as people type; others' cursors are shown. */
  live?: { fragment: Y.XmlFragment; awareness: Awareness; user: { name: string; color: string } }
}

/** Rich text of the Text web part (TipTap, MIT): headings, lists, quote, links, alignment, tables, theme colours. The server filters the HTML again. */
export default function RichTextEditor({ html = '', onChange, label, live }: Props) {
  const { t } = useTranslation()
  const editor = useEditor(
    {
      extensions: live
        ? [
            ...textExtensions(true),
            Collaboration.configure({ fragment: live.fragment }),
            CollaborationCaret.configure({ provider: { awareness: live.awareness }, user: live.user }),
          ]
        : textExtensions(),
      content: live ? undefined : html,
      editorProps: { attributes: { class: 'bs-rte bs-rte-editing', 'aria-label': label, role: 'textbox', 'aria-multiline': 'true' } },
      onUpdate: ({ editor: e }) => onChange?.(e.getHTML()),
    },
    // A web part moved or a session restarted brings another shared text: a new editor for it.
    [live?.fragment],
  )

  // Undo / redo of the page may replace the HTML from outside (without a live session).
  useEffect(() => {
    if (!live && editor && !editor.isFocused && editor.getHTML() !== html) editor.commands.setContent(html, { emitUpdate: false })
  }, [editor, html, live])

  if (!editor) return null
  const btn = (active: boolean, title: string, icon: ReactNode, run: () => void) => (
    <Tooltip title={title}>
      <Button size="small" type={active ? 'primary' : 'text'} icon={icon} aria-label={title} aria-pressed={active} onMouseDown={(e) => e.preventDefault()} onClick={run} />
    </Tooltip>
  )
  const setLink = (href: string) => {
    const url = href.trim()
    if (!url) editor.chain().focus().unsetMark('link').run()
    else if (/^(https?:|mailto:|\/(?!\/)|#)/i.test(url)) editor.chain().focus().setMark('link', { href: url }).run()
  }
  return (
    <div className="bs-rte-wrapper">
      <Space wrap size={2} className="bs-rte-toolbar" role="toolbar" aria-label={t('pages.rte.toolbar')}>
        <Dropdown
          trigger={['click']}
          menu={{
            items: [
              { key: 'p', label: t('pages.rte.paragraph') },
              { key: '1', label: t('pages.rte.heading', { level: 1 }) },
              { key: '2', label: t('pages.rte.heading', { level: 2 }) },
              { key: '3', label: t('pages.rte.heading', { level: 3 }) },
              { key: 'q', label: t('pages.rte.quote') },
              { key: 'c', label: t('pages.rte.codeBlock') },
            ],
            onClick: ({ key }) => {
              const c = editor.chain().focus()
              if (key === 'p') c.setParagraph().run()
              else if (key === 'q') c.toggleBlockquote().run()
              else if (key === 'c') c.toggleCodeBlock().run()
              else c.toggleHeading({ level: Number(key) as 1 | 2 | 3 }).run()
            },
          }}
        >
          <Button size="small">{t('pages.rte.style')}</Button>
        </Dropdown>
        {btn(editor.isActive('bold'), t('pages.rte.bold'), <BoldOutlined />, () => editor.chain().focus().toggleBold().run())}
        {btn(editor.isActive('italic'), t('pages.rte.italic'), <ItalicOutlined />, () => editor.chain().focus().toggleItalic().run())}
        {btn(editor.isActive('underline'), t('pages.rte.underline'), <UnderlineOutlined />, () => editor.chain().focus().toggleUnderline().run())}
        {btn(editor.isActive('strike'), t('pages.rte.strike'), <StrikethroughOutlined />, () => editor.chain().focus().toggleStrike().run())}
        <Divider orientation="vertical" />
        {btn(editor.isActive('bulletList'), t('pages.rte.bullets'), <UnorderedListOutlined />, () => editor.chain().focus().toggleBulletList().run())}
        {btn(editor.isActive('orderedList'), t('pages.rte.numbers'), <OrderedListOutlined />, () => editor.chain().focus().toggleOrderedList().run())}
        {btn(editor.isActive({ textAlign: 'left' }), t('pages.rte.alignLeft'), <AlignLeftOutlined />, () => editor.chain().focus().setTextAlign('left').run())}
        {btn(editor.isActive({ textAlign: 'center' }), t('pages.rte.alignCenter'), <AlignCenterOutlined />, () => editor.chain().focus().setTextAlign('center').run())}
        {btn(editor.isActive({ textAlign: 'right' }), t('pages.rte.alignRight'), <AlignRightOutlined />, () => editor.chain().focus().setTextAlign('right').run())}
        <Divider orientation="vertical" />
        <Popover
          trigger="click"
          content={
            <Input.Search
              placeholder="https://…"
              enterButton={t('common.save')}
              defaultValue={(editor.getAttributes('link').href as string | undefined) ?? ''}
              onSearch={setLink}
              style={{ width: 300 }}
            />
          }
        >
          <Button size="small" type={editor.isActive('link') ? 'primary' : 'text'} icon={<LinkOutlined />} aria-label={t('pages.rte.link')} />
        </Popover>
        <Popover
          trigger="click"
          content={
            <Space>
              {THEME_COLORS.map((c) => (
                <button key={c} type="button" className="bs-color-dot" style={{ background: c }} aria-label={c} onClick={() => editor.chain().focus().setColor(c).run()} />
              ))}
              <Button size="small" onClick={() => editor.chain().focus().unsetColor().run()}>
                {t('pages.rte.noColor')}
              </Button>
            </Space>
          }
        >
          <Button size="small" type="text" icon={<FontColorsOutlined />} aria-label={t('pages.rte.color')} />
        </Popover>
        {btn(editor.isActive('table'), t('pages.rte.table'), <TableOutlined />, () =>
          editor.isActive('table') ? editor.chain().focus().addRowAfter().run() : editor.chain().focus().insertTable({ rows: 3, cols: 3, withHeaderRow: true }).run(),
        )}
        {editor.isActive('table') && (
          <>
            <Button size="small" onClick={() => editor.chain().focus().addColumnAfter().run()}>
              {t('pages.rte.addColumn')}
            </Button>
            <Button size="small" danger onClick={() => editor.chain().focus().deleteTable().run()}>
              {t('pages.rte.deleteTable')}
            </Button>
          </>
        )}
      </Space>
      <EditorContent editor={editor} />
    </div>
  )
}

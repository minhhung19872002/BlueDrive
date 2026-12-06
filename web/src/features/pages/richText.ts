import { getSchema, type Extensions } from '@tiptap/core'
import StarterKit from '@tiptap/starter-kit'
import TextAlign from '@tiptap/extension-text-align'
import { TableKit } from '@tiptap/extension-table'
import { Color, TextStyle } from '@tiptap/extension-text-style'
import Highlight from '@tiptap/extension-highlight'
import type { Schema } from '@tiptap/pm/model'

/**
 * Extensions of the Text web part's editor. Shared with the live session (Phase 11), which turns the shared text back into HTML with the
 * same schema. In a live session the shared document keeps the history (Yjs), so the editor's own undo / redo is left out.
 */
export function textExtensions(live = false): Extensions {
  return [
    StarterKit.configure({
      heading: { levels: [1, 2, 3, 4] },
      link: { openOnClick: false, autolink: true, defaultProtocol: 'https' },
      ...(live ? { undoRedo: false as const } : {}),
    }),
    TextAlign.configure({ types: ['heading', 'paragraph'] }),
    TableKit.configure({ table: { resizable: false } }),
    TextStyle,
    Color,
    Highlight,
  ]
}

let schema: Schema | null = null

/** The Text web part's document schema (built once). */
export function textSchema(): Schema {
  schema ??= getSchema(textExtensions(true))
  return schema
}

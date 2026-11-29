import { createContext, useContext, useEffect, useState } from 'react'
import { getDownloadUrl } from '@/api/drive'
import type { Page } from '@/api/pages'
import type { Site } from '@/api/sites'

export interface PageHeading {
  id: string
  text: string
  level: number
}

/** What web parts need from the page around them. */
export interface WebPartEnv {
  site: Site
  page?: Page
  media: Record<string, string>
  editing: boolean
  headings: PageHeading[]
}

export const WebPartEnvContext = createContext<WebPartEnv | null>(null)

export function useWebPartEnv(): WebPartEnv {
  const env = useContext(WebPartEnvContext)
  if (!env) throw new Error('WebPartEnvContext missing')
  return env
}

/** A file's address for img / video / iframe: from the page's media map, otherwise a short-lived inline link (new uploads in the editor). */
export function useFileUrl(fileId: string | undefined, inline = true): string | undefined {
  const env = useContext(WebPartEnvContext)
  const known = fileId ? env?.media[fileId] : undefined
  const [fetched, setFetched] = useState<{ id: string; url: string } | null>(null)
  useEffect(() => {
    if (!fileId || known) return
    let alive = true
    getDownloadUrl(fileId, inline)
      .then((r) => alive && setFetched({ id: fileId, url: r.url }))
      .catch(() => undefined)
    return () => {
      alive = false
    }
  }, [fileId, known, inline])
  return known ?? (fetched && fetched.id === fileId ? fetched.url : undefined)
}

/** Slug of a heading text (anchors "#…" of the table of contents and "Sao chép liên kết"). */
export function headingId(text: string, taken: Set<string>): string {
  let base = text
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .replace(/[đĐ]/g, 'd')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 60)
  if (!base || !/^[a-z]/.test(base)) base = `h-${base || 'section'}`
  let id = base
  for (let i = 2; taken.has(id); i++) id = `${base}-${i}`
  taken.add(id)
  return id
}

/** Headings h1–h3 of HTML, given anchor ids (stable for the same text and order). */
export function anchorHeadings(html: string, taken: Set<string>, out: PageHeading[]): string {
  if (!html || typeof DOMParser === 'undefined') return html
  const doc = new DOMParser().parseFromString(`<div>${html}</div>`, 'text/html')
  doc.querySelectorAll('h1, h2, h3').forEach((h) => {
    const text = h.textContent?.trim() ?? ''
    if (!text) return
    const id = headingId(text, taken)
    h.setAttribute('id', id)
    out.push({ id, text, level: Number(h.tagName[1]) })
  })
  return doc.body.firstElementChild?.innerHTML ?? html
}

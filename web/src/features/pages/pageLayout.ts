import type { PageContent } from '@/api/pages'
import { anchorHeadings, type PageHeading } from './webparts/context'

export const SECTION_COLUMNS: Record<string, string> = {
  one: '1fr',
  two: '1fr 1fr',
  three: '1fr 1fr 1fr',
  oneThirdLeft: '1fr 2fr',
  oneThirdRight: '2fr 1fr',
  fullWidth: '1fr',
}

/** Text web parts get anchors on their headings; the list feeds the table of contents (S-305, "liên kết neo"). */
export function withAnchors(content: PageContent): { content: PageContent; headings: PageHeading[] } {
  const taken = new Set<string>()
  const headings: PageHeading[] = []
  const sections = content.sections.map((s) => ({
    ...s,
    columns: s.columns.map((c) => ({
      webParts: c.webParts.map((w) =>
        w.type === 'text' || w.type === 'markdown' ? { ...w, props: { ...w.props, html: anchorHeadings(String(w.props.html ?? ''), taken, headings) } } : w,
      ),
    })),
  }))
  return { content: { ...content, sections }, headings }
}


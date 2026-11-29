import type { PageContent } from '@/api/pages'

export interface A11yIssue {
  /** i18n key of the message. */
  key: string
  webPartId?: string
  sectionId?: string
  params?: Record<string, string | number>
}

/**
 * Basic accessibility check of the editor (spec 6.2.4, 8): images without text alternative, heading levels that jump, frames and videos
 * without a title, text on an image background (contrast cannot be guaranteed by the theme there).
 */
export function checkAccessibility(content: PageContent, title: string): A11yIssue[] {
  const issues: A11yIssue[] = []
  if (!title.trim()) issues.push({ key: 'pages.a11y.noTitle' })
  if (content.titleArea && (content.titleArea.style === 'image' || content.titleArea.style === 'overlap') && content.titleArea.imageFileId)
    issues.push({ key: 'pages.a11y.titleImageContrast' })
  let lastLevel = 1 // the page title is the h1
  for (const section of content.sections) {
    if (section.background?.kind === 'image') issues.push({ key: 'pages.a11y.sectionImageContrast', sectionId: section.id })
    for (const column of section.columns)
      for (const wp of column.webParts) {
        const p = wp.props
        if (wp.type === 'image' && !String(p.alt ?? '').trim()) issues.push({ key: 'pages.a11y.imageAlt', webPartId: wp.id })
        if (wp.type === 'imageGallery' && Array.isArray(p.images))
          (p.images as { alt?: string }[]).forEach((img, i) => !img.alt?.trim() && issues.push({ key: 'pages.a11y.galleryAlt', webPartId: wp.id, params: { n: i + 1 } }))
        if ((wp.type === 'embed' || wp.type === 'video') && !String(p.title ?? '').trim()) issues.push({ key: 'pages.a11y.frameTitle', webPartId: wp.id })
        if ((wp.type === 'button' || wp.type === 'callToAction') && !String(p.label ?? p.buttonLabel ?? '').trim()) issues.push({ key: 'pages.a11y.buttonLabel', webPartId: wp.id })
        if ((wp.type === 'text' || wp.type === 'markdown') && typeof DOMParser !== 'undefined') {
          const doc = new DOMParser().parseFromString(String(p.html ?? ''), 'text/html')
          doc.querySelectorAll('h1, h2, h3, h4').forEach((h) => {
            const level = Number(h.tagName[1])
            if (level > lastLevel + 1) issues.push({ key: 'pages.a11y.headingJump', webPartId: wp.id, params: { from: lastLevel, to: level } })
            lastLevel = level
          })
          doc.querySelectorAll('a').forEach((a) => !a.textContent?.trim() && issues.push({ key: 'pages.a11y.emptyLink', webPartId: wp.id }))
        }
      }
  }
  return issues
}

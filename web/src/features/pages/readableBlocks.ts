export interface ReaderBlock {
  tag: 'h' | 'p' | 'li'
  text: string
}

/** The readable text of the page as shown: headings, paragraphs and list items, in order, without controls. */
export function readableBlocks(root: HTMLElement | null): ReaderBlock[] {
  if (!root) return []
  const out: ReaderBlock[] = []
  root.querySelectorAll<HTMLElement>('h1, h2, h3, h4, h5, h6, p, li, blockquote, figcaption').forEach((el) => {
    if (el.closest('button, [role="button"], .bs-sr-only, [aria-hidden="true"], nav')) return
    // A paragraph inside a list item is read with the item.
    if (el.tagName !== 'LI' && el.parentElement?.closest('li')) return
    const text = el.innerText.replace(/\s+/g, ' ').trim()
    if (!text) return
    out.push({ tag: /^H\d$/.test(el.tagName) ? 'h' : el.tagName === 'LI' ? 'li' : 'p', text })
  })
  return out
}


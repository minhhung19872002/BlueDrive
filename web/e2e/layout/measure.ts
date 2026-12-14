import type { Page } from '@playwright/test'

export interface LayoutProblem {
  kind: 'page-scrolls-sideways' | 'outside-viewport' | 'clipped-control' | 'overlap'
  what: string
  detail: string
}

/**
 * Measures the page as it is shown: the document must not scroll sideways, nothing visible may stick out of the viewport
 * (unless an ancestor scrolls or clips it on purpose, such as a wide table in its own scroller), buttons must fit their text,
 * and the header's controls must not lie on top of each other.
 */
export function measureLayout(page: Page): Promise<LayoutProblem[]> {
  return page.evaluate(() => {
    const problems: { kind: string; what: string; detail: string }[] = []
    const vw = document.documentElement.clientWidth
    const describe = (el: Element) => {
      const cls = [...el.classList].filter((c) => !/^css-|^ant-(?:col|row)-/.test(c)).slice(0, 3).join('.')
      const text = (el.textContent ?? '').trim().replace(/\s+/g, ' ').slice(0, 40)
      return `${el.tagName.toLowerCase()}${cls ? '.' + cls : ''}${text ? ` "${text}"` : ''}`
    }
    const visible = (el: Element) => {
      const style = getComputedStyle(el)
      if (style.visibility === 'hidden' || style.display === 'none' || Number(style.opacity) === 0) return false
      const r = el.getBoundingClientRect()
      return r.width > 0 && r.height > 0
    }
    /** An ancestor that scrolls or clips horizontally takes care of what lies past its edge. */
    const clippedByAncestor = (el: Element) => {
      for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
        const o = getComputedStyle(p).overflowX
        if (o === 'auto' || o === 'scroll' || o === 'hidden' || o === 'clip') {
          const r = p.getBoundingClientRect()
          if (r.right <= vw + 1 && r.left >= -1) return true
        }
      }
      return false
    }

    const root = document.scrollingElement ?? document.documentElement
    if (root.scrollWidth > root.clientWidth + 1)
      problems.push({ kind: 'page-scrolls-sideways', what: 'document', detail: `${root.scrollWidth} > ${root.clientWidth}` })

    const offenders: Element[] = []
    for (const el of document.body.querySelectorAll('*')) {
      if (el.closest('.ant-drawer:not(.ant-drawer-open), .ant-tooltip, .ant-popover, .ant-dropdown, .ant-select-dropdown, [aria-hidden="true"]')) continue
      if (!visible(el)) continue
      const r = el.getBoundingClientRect()
      if (r.right <= vw + 1 && r.left >= -1) continue
      if (getComputedStyle(el).position === 'fixed' && r.left >= vw) continue // slid out on purpose
      if (clippedByAncestor(el)) continue
      if (offenders.some((o) => o.contains(el))) continue
      offenders.push(el)
    }
    for (const el of offenders.slice(0, 8)) {
      const r = el.getBoundingClientRect()
      problems.push({ kind: 'outside-viewport', what: describe(el), detail: `left ${Math.round(r.left)}, right ${Math.round(r.right)} of ${vw}` })
    }

    for (const el of document.querySelectorAll('button, .ant-btn, .ant-tag')) {
      if (!visible(el) || el.closest('[aria-hidden="true"]')) continue
      const style = getComputedStyle(el)
      if (style.textOverflow === 'ellipsis') continue
      if (el.scrollWidth > el.clientWidth + 2 && style.overflow !== 'visible')
        problems.push({ kind: 'clipped-control', what: describe(el), detail: `${el.scrollWidth} > ${el.clientWidth}` })
    }

    const header = document.querySelector('.bd-header, .bd-site-header')
    if (header) {
      const parts = [...header.querySelectorAll(':scope > *, .bd-header-actions > *')].filter(visible).filter((el) => !el.classList.contains('bd-header-actions'))
      for (let i = 0; i < parts.length; i++)
        for (let j = i + 1; j < parts.length; j++) {
          const a = parts[i].getBoundingClientRect()
          const b = parts[j].getBoundingClientRect()
          const w = Math.min(a.right, b.right) - Math.max(a.left, b.left)
          const h = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top)
          if (w > 2 && h > 2) problems.push({ kind: 'overlap', what: `${describe(parts[i])} × ${describe(parts[j])}`, detail: `${Math.round(w)}×${Math.round(h)} px` })
        }
    }
    return problems as never
  })
}

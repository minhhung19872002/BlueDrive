// AntD icons render <span role="img" aria-label="<icon name>">: inside a named button or link, screen readers read the English icon
// name before the label ("edit Sửa", "upload Tải lên"). An icon still carrying its default name is hidden from the accessibility
// tree when its control is named otherwise, or when it stands alone as decoration. Icons given a real aria-label are left alone,
// and so is the only name of an icon-only control (a nameless button is worse than an English one).

const CONTROL = 'button, a, [role="button"], [role="link"], [role="menuitem"], [role="tab"], [role="option"], [role="treeitem"], [role="checkbox"], [role="radio"], [role="switch"]'

function defaultName(icon: Element): boolean {
  const label = icon.getAttribute('aria-label')
  return !!label && icon.classList.contains(`anticon-${label}`)
}

function hasOtherName(control: Element): boolean {
  if (control.getAttribute('aria-label')?.trim() || control.hasAttribute('aria-labelledby') || control.getAttribute('title')?.trim()) return true
  return (control.textContent ?? '').trim().length > 0
}

function fix(icon: Element) {
  if (icon.hasAttribute('aria-hidden') || icon.hasAttribute('tabindex') || !defaultName(icon)) return
  const control = icon.closest(CONTROL)
  if (control && !hasOtherName(control)) return
  icon.setAttribute('aria-hidden', 'true')
}

export function hideRedundantIconNames(root: ParentNode) {
  if (root instanceof Element && root.matches('.anticon[role="img"]')) fix(root)
  root.querySelectorAll('.anticon[role="img"]').forEach(fix)
}

/** Applies the rule to the current document and to everything rendered later. */
export function watchIconNames(target: HTMLElement = document.body) {
  hideRedundantIconNames(target)
  const observer = new MutationObserver((records) => {
    for (const r of records) {
      if (r.type === 'childList') {
        r.addedNodes.forEach((n) => n instanceof Element && hideRedundantIconNames(n))
        // A label added next to an existing icon (e.g. a button whose text arrives later).
        const control = r.target instanceof Element ? r.target.closest(CONTROL) : null
        if (control) control.querySelectorAll('.anticon[role="img"]').forEach(fix)
      }
    }
  })
  observer.observe(target, { childList: true, subtree: true })
  return observer
}

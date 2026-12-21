import { expect, test, type Page } from '@playwright/test'
import { IDS, mockApi } from './mockApi'

/**
 * SP-327 — Windows high contrast: with forced colours the browser drops backgrounds and shadows, so a state shown only by them
 * disappears. Every selected / checked state below must take the system Highlight colour, and a focused text box an outline
 * (global.css "Windows high contrast"). Screens are chosen so that each state appears at least once.
 */
const SCREENS = ['/my-drive', '/profile', '/admin/labels', '/storage', `/sites/${IDS.site}`, '/admin/users', '/search', '/admin/retention', '/shared', '/support', '/admin/backups']

/** State selector → the property that must be Highlight. */
const STATES: Record<string, 'background-color'> = {
  '.ant-menu-item-selected': 'background-color',
  '.ant-segmented-item-selected': 'background-color',
  '.ant-switch-checked': 'background-color',
  '.ant-tabs-ink-bar': 'background-color',
  '.ant-checkbox-checked': 'background-color',
  '.ant-radio-checked': 'background-color',
  '.ant-radio-button-wrapper-checked': 'background-color',
  '.bd-row-selected > td': 'background-color',
}

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
})

async function open(page: Page, screen: string) {
  await page.emulateMedia({ forcedColors: 'active' })
  await page.setViewportSize({ width: 1366, height: 768 })
  await page.goto(screen)
  await page.waitForLoadState('networkidle')
  await page.waitForTimeout(300)
}

/** The colours the browser gives Highlight / Canvas in this mode. */
const systemColor = (page: Page, name: string) =>
  page.evaluate((n) => {
    const probe = document.createElement('div')
    probe.style.cssText = `forced-color-adjust:none;background-color:${n}`
    document.body.append(probe)
    const c = getComputedStyle(probe).backgroundColor
    probe.remove()
    return c
  }, name)

test('selected and checked states keep showing in high contrast', async ({ page }) => {
  const seen = new Set<string>()
  const wrong: string[] = []
  for (const screen of SCREENS) {
    await open(page, screen)
    expect(await page.evaluate(() => matchMedia('(forced-colors: active)').matches)).toBe(true)
    // A row ticked in the file list (the selection column).
    if (screen === '/my-drive') {
      await page.locator('.ant-table-tbody tr.ant-table-row .ant-checkbox').first().click()
      await page.waitForTimeout(600) // the cell background fades in
    }
    const highlight = await systemColor(page, 'Highlight')
    const found = await page.evaluate((states) => {
      const out: { sel: string; value: string }[] = []
      for (const [sel, prop] of Object.entries(states))
        for (const e of [...document.querySelectorAll(sel)].slice(0, 3)) {
          const r = (e as HTMLElement).getBoundingClientRect()
          if (r.width === 0 && r.height === 0) continue
          out.push({ sel, value: getComputedStyle(e).getPropertyValue(prop) })
        }
      return out
    }, STATES)
    for (const f of found) {
      seen.add(f.sel)
      if (f.value !== highlight) wrong.push(`${screen} ${f.sel}: ${f.value} (Highlight is ${highlight})`)
    }
  }
  expect(wrong).toEqual([])
  expect([...seen].sort()).toEqual(Object.keys(STATES).sort())
})

test('an unchecked switch keeps its outline and a focused text box an outline in high contrast', async ({ page }) => {
  await open(page, '/profile')
  const sw = page.locator('.ant-switch:not(.ant-switch-checked)').first()
  if (await sw.count()) expect(await sw.evaluate((e) => getComputedStyle(e).outlineStyle)).toBe('solid')

  await open(page, '/my-drive')
  let ring: { style: string; width: number } | null = null
  for (let i = 0; i < 15 && !ring; i++) {
    await page.keyboard.press('Tab')
    ring = await page.evaluate(() => {
      const e = document.activeElement as HTMLElement | null
      if (!e || e.tagName !== 'INPUT' || (e as HTMLInputElement).type === 'checkbox') return null
      const box = (e.closest('.ant-input-affix-wrapper, .ant-select, .ant-picker') as HTMLElement | null) ?? e
      const s = getComputedStyle(box)
      return { style: s.outlineStyle, width: parseFloat(s.outlineWidth) }
    })
  }
  expect(ring, 'a text box is reached by Tab').not.toBeNull()
  // The browser paints the outline in its own text colour; what matters is that there is one.
  expect(ring!.style).toBe('solid')
  expect(ring!.width).toBeGreaterThanOrEqual(2)
})

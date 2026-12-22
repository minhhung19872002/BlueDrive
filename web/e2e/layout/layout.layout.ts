import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { expect, test } from '@playwright/test'
import { measureLayout, type LayoutProblem } from './measure'
import { IDS, mockApi, unknownPaths } from './mockApi'

/**
 * Responsive layout: every screen at phone, tablet, laptop and desktop sizes, light and dark, must not scroll sideways,
 * push anything out of the viewport, clip a button or stack header controls on top of each other.
 * Runs against the web app alone (Vite) with the API stubbed (mockApi.ts): `npx playwright test -c playwright.layout.config.ts`.
 * LAYOUT_AUDIT=1 records every finding and a screenshot per screen in layout-report/ instead of failing.
 */

export const VIEWPORTS = [
  { name: 'phone', width: 375, height: 812 },
  { name: 'tablet', width: 768, height: 1024 },
  { name: 'laptop', width: 1366, height: 768 },
  { name: 'desktop', width: 1920, height: 1080 },
] as const
const SCHEMES = ['light', 'dark'] as const
const AUDIT = process.env.LAYOUT_AUDIT === '1'
const REPORT = join(import.meta.dirname, '..', '..', 'layout-report')

/** Screens of the app: the routes of src/routes.tsx, with ids filled in; the ones that only redirect or embed another product are left out. */
function screens(): string[] {
  const text = readFileSync(join(import.meta.dirname, '..', '..', 'src', 'routes.tsx'), 'utf8')
  const paths = [...text.matchAll(/path(?:=|: )['"]([^'"]+)['"]/g)].map((m) => m[1])
  const skip = /^\/?(login|connect\/authorize|auth\/done|oo-desktop.*|picker|files\/:id\/(office|edit)|\*|admin|forms\/:token|renew\/.*|request-access\/:id|ownership\/:id|print\/.*)$/
  const out = new Set<string>(['/'])
  for (const p of paths) {
    if (skip.test(p) || p === '/') continue
    const filled = p
      .replace(/^\/?/, '/')
      .replace('workspaces/:id', `workspaces/${IDS.workspace}`)
      .replace('photos/albums/:id', `photos/albums/${IDS.file}`)
      .replace('files/:id', `files/${IDS.file}`)
      .replace('sites/:alias/*', `sites/${IDS.site}`)
      .replace('s/:token', 's/public-link-token')
      .replace('r/:token', 'r/file-request-token')
    if (!filled.includes(':')) out.add(filled)
  }
  // A site's own screens (pages, contents, news, lists, settings…) are nested routes of SitePage.
  const site = readFileSync(join(import.meta.dirname, '..', '..', 'src', 'pages', 'sites', 'SitePage.tsx'), 'utf8')
  for (const [, p] of site.matchAll(/<Route path="([^"*]+)"/g)) {
    out.add(`/sites/${IDS.site}/${p.replace(':pageKey', 'home').replace(/:(libraryId|listId)/, IDS.file)}`)
  }
  return [...out]
}

const results: Record<string, Record<string, LayoutProblem[] | string>> = {}

// The audit gathers one report; a check run spreads the screens over the workers.
test.describe.configure({ mode: AUDIT ? 'serial' : 'parallel' })

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
})

for (const screen of screens()) {
  test(`layout ${screen}`, async ({ page }) => {
    const crashes: string[] = []
    page.on('pageerror', (e) => crashes.push(`${e.message} @ ${(e.stack ?? '').split('\n').slice(1, 3).join(' ').replace(/http:\/\/[^/]+/g, '')}`))
    const found: string[] = []
    const crashed: string[] = []
    results[screen] = {}
    for (const scheme of SCHEMES) {
      await page.emulateMedia({ colorScheme: scheme })
      for (const vp of VIEWPORTS) {
        await page.setViewportSize({ width: vp.width, height: vp.height })
        crashes.length = 0
        await page.goto(screen)
        await page.waitForLoadState('networkidle')
        await page.waitForTimeout(300)
        const key = `${vp.name}-${scheme}`
        const problems = await measureLayout(page)
        results[screen][key] = crashes.length ? `crashed: ${crashes.join(' | ')}` : problems
        if (crashes.length) crashed.push(`${key}: ${crashes.join(' | ')}`)
        for (const p of problems) found.push(`${key} ${p.kind}: ${p.what} (${p.detail})`)
        if (AUDIT) {
          const dir = join(REPORT, screen.replace(/^\//, '').replace(/[/:]/g, '_') || 'home')
          mkdirSync(dir, { recursive: true })
          await page.screenshot({ path: join(dir, `${key}.png`), fullPage: false })
        }
      }
    }
    if (AUDIT) return
    expect(crashed, 'the screen renders').toEqual([])
    expect(found, `layout of ${screen}`).toEqual([])
  })
}

test.afterAll(() => {
  if (!AUDIT) return
  mkdirSync(REPORT, { recursive: true })
  // Runs limited with -g add their screens to the report of earlier runs.
  const file = join(REPORT, 'report.json')
  const before = existsSync(file) ? (JSON.parse(readFileSync(file, 'utf8')) as { results: typeof results; unknownPaths: string[] }) : { results: {}, unknownPaths: [] }
  const merged = { results: { ...before.results, ...results }, unknownPaths: [...new Set([...before.unknownPaths, ...unknownPaths])] }
  writeFileSync(file, JSON.stringify(merged, null, 2))
})

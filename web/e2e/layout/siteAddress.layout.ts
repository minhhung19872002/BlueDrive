import { expect, test, type Page } from '@playwright/test'
import { measureLayout } from './measure'
import { IDS, mockApi } from './mockApi'
import { VIEWPORTS } from './viewports'

/** BlueSite at an address of its own: its header and menu instead of BlueDrive's, and one way back to BlueDrive. */
const DRIVE = 'https://drive.example.test'

async function at(page: Page, host: string, more: object = {}) {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.route(/\/api\/v1\/auth\/mode/, (r) => r.fulfill({ json: { mode: 'blueid', host, driveUrl: DRIVE, ...more } }))
}

for (const path of ['/', '/lists', '/sites/requests', '/sites/search', '/sites/admin/sites', `/sites/${IDS.site}`, `/files/${IDS.file}`])
  test(`BlueSite shell ${path}`, async ({ page }) => {
    await at(page, 'site')
    const crashes: string[] = []
    page.on('pageerror', (e) => crashes.push(e.message))
    const found: string[] = []
    for (const scheme of ['light', 'dark'] as const) {
      await page.emulateMedia({ colorScheme: scheme })
      for (const vp of VIEWPORTS) {
        await page.setViewportSize({ width: vp.width, height: vp.height })
        await page.goto(path)
        await page.waitForLoadState('networkidle')
        await page.waitForTimeout(300)
        for (const p of await measureLayout(page)) found.push(`${vp.name}-${scheme} ${p.kind}: ${p.what} (${p.detail})`)
        await page.screenshot({ path: `layout-report/bluesite/${path.replaceAll('/', '_')}-${vp.name}-${scheme}.png` })
      }
    }
    expect(crashes).toEqual([])
    expect(found).toEqual([])
  })

test('BlueSite has its own name and menu, and none of BlueDrive', async ({ page }) => {
  await at(page, 'site')
  await page.setViewportSize({ width: 1366, height: 768 })
  await page.goto('/')
  await expect(page).toHaveTitle(/BlueSite/)
  const header = page.getByRole('banner')
  await expect(header.getByRole('menuitem', { name: 'Home' })).toBeVisible()
  await expect(header.getByRole('link', { name: /BlueDrive/ })).toHaveAttribute('href', DRIVE)
  for (const drive of ['My files', 'Recent', 'Shared', 'Recycle bin']) await expect(page.getByRole('menuitem', { name: drive, exact: true })).toHaveCount(0)
  // A screen of BlueDrive opens at BlueDrive.
  await page.route(`${DRIVE}/**`, (r) => r.fulfill({ contentType: 'text/html', body: 'drive' }))
  await page.goto('/recent?x=1')
  await page.waitForURL(`${DRIVE}/recent?x=1`)
})

test('a name nobody has says so, without asking to sign in', async ({ page }) => {
  await at(page, 'unknown')
  let signIns = 0
  await page.route(/\/api\/v1\/auth\/signin/, (r) => (signIns++, r.fulfill({ body: '' })))
  await page.goto('/sites/news')
  await expect(page.locator('.ant-result-404')).toBeVisible()
  await expect(page.getByRole('link', { name: /BlueDrive/ })).toHaveAttribute('href', DRIVE)
  expect(signIns).toBe(0)
})

test('a changed name and the common address lead on', async ({ page }) => {
  await at(page, 'moved', { siteUrl: 'https://new.example.test' })
  await page.route('https://new.example.test/**', (r) => r.fulfill({ contentType: 'text/html', body: 'new' }))
  await page.goto('/sites/news?tab=1#top')
  await page.waitForURL('https://new.example.test/sites/news?tab=1#top')

  await page.route(/\/api\/v1\/auth\/mode/, (r) => r.fulfill({ json: { mode: 'blueid', host: 'root', driveUrl: DRIVE } }))
  await page.route(/\/api\/v1\/auth\/signin/, (r) => r.fulfill({ contentType: 'text/html', body: 'sign in' }))
  await page.goto('/sites/news?tab=1')
  await page.waitForURL(/\/api\/v1\/auth\/signin\?returnUrl=%2Fsites%2Fnews%3Ftab%3D1$/)
})

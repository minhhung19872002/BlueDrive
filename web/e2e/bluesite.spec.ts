import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

/**
 * BlueSite end to end (Phase 12): a site with a published page, the site search box and results, site analytics, the admin center,
 * and basic accessibility checks (names of controls, alternative text, no horizontal scroll at 375 px).
 * Needs the BlueSite licence enabled on the server (`bluesite.enabled`) — the test turns it on through the settings API.
 */

async function api(page: Page): Promise<{ request: APIRequestContext; headers: Record<string, string> }> {
  await page.goto('/')
  const token = await page.evaluate(() => {
    const raw = localStorage.getItem('bluedrive-auth')
    return raw ? (JSON.parse(raw) as { state?: { accessToken?: string } }).state?.accessToken ?? null : null
  })
  expect(token, 'signed in').toBeTruthy()
  return { request: page.request, headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' } }
}

async function noHorizontalScroll(page: Page) {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
  expect(overflow, 'no horizontal scroll').toBeLessThanOrEqual(1)
}

async function controlsHaveNames(page: Page) {
  // Every button, link and form control has an accessible name; every image has alt text (WCAG 1.1.1, 4.1.2).
  const unnamed = await page.evaluate(() => {
    const bad: string[] = []
    document.querySelectorAll('main button, main a[href], main input:not([type=hidden]), main [role=button]').forEach((el) => {
      const e = el as HTMLElement
      // Hidden, or out of the tab order (AntD's clear icons): not a control a keyboard or screen reader user reaches.
      if (e.offsetParent === null || e.getAttribute('tabindex') === '-1') return
      const inner = [...e.querySelectorAll('[aria-label]')].map((x) => x.getAttribute('aria-label')).join('')
      const name = (e.getAttribute('aria-label') ?? '') + (e.getAttribute('aria-labelledby') ? 'x' : '') + (e.getAttribute('title') ?? '') + (e.textContent ?? '').trim()
        + inner + ((e as HTMLInputElement).placeholder ?? '') + (e.id && document.querySelector(`label[for="${e.id}"]`) ? 'x' : '')
      if (!name.trim()) bad.push(e.outerHTML.slice(0, 120))
    })
    document.querySelectorAll('main img').forEach((img) => {
      if (!img.hasAttribute('alt')) bad.push(img.outerHTML.slice(0, 120))
    })
    return bad
  })
  expect(unnamed, 'controls without accessible names').toEqual([])
}

test('BlueSite: site, published page, search, analytics, admin center', async ({ page }) => {
  test.setTimeout(120_000)
  const { request, headers } = await api(page)
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2e${Date.now().toString(36)}`
  const alias = `e2e-${marker}`
  const created = await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `E2E site ${marker}`, alias, privacy: 'private', language: 'vi', timeZone: 'Asia/Ho_Chi_Minh' },
  })
  expect(created.ok(), await created.text()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }
  const pageResponse = await request.post(`/api/v1/sites/${site.id}/pages`, { headers, data: { title: `Báo cáo ${marker}`, layout: 'article' } })
  const pageId = ((await pageResponse.json()) as { id: string }).id
  expect((await request.post(`/api/v1/pages/${pageId}/checkout`, { headers })).ok()).toBeTruthy()
  const content = {
    schemaVersion: 1,
    titleArea: { style: 'plain', showAuthor: true, showPublishedDate: true },
    sections: [{ id: 's1', layout: 'one', columns: [{ webParts: [{ id: 'w1', type: 'text', props: { html: `<p>Kế hoạch dân số ${marker}</p>` } }] }] }],
  }
  expect((await request.put(`/api/v1/pages/${pageId}/content`, { headers, data: { content } })).ok()).toBeTruthy()
  expect((await request.post(`/api/v1/pages/${pageId}/publish`, { headers, data: { comment: 'e2e' } })).ok()).toBeTruthy()

  // The published page.
  await page.goto(`/sites/${alias}/pages/${pageId}`)
  await expect(page.getByText(`Kế hoạch dân số ${marker}`)).toBeVisible({ timeout: 20_000 })
  await controlsHaveNames(page)

  // Search from the site's box: accent-insensitive, the page is found with the match highlighted.
  const box = page.getByRole('combobox', { name: /tìm kiếm|search/i }).or(page.getByPlaceholder(/tìm trong site|search this site/i)).first()
  await box.fill(`ke hoach ${marker}`)
  await box.press('Enter')
  await expect(page).toHaveURL(/\/sites\/search\?/)
  await expect(page.getByRole('link', { name: new RegExp(`Báo cáo ${marker}`) })).toBeVisible({ timeout: 20_000 })
  await expect(page.locator('.bs-search-snippet mark').first()).toBeVisible()

  // Analytics (the owner may see them) and the admin center.
  await page.goto(`/sites/${alias}/analytics`)
  await expect(page.getByRole('heading', { name: /lượt dùng site|site usage/i })).toBeVisible({ timeout: 20_000 })
  await page.goto(`/sites/admin/sites?status=active`)
  await page.getByPlaceholder(/tìm site|search sites/i).fill(marker)
  await page.getByPlaceholder(/tìm site|search sites/i).press('Enter')
  await expect(page.getByRole('button', { name: `E2E site ${marker}` })).toBeVisible({ timeout: 20_000 })
  // Dates use the locale format (not a literal "L").
  await expect(page.getByRole('row', { name: new RegExp(marker) }).getByRole('cell', { name: /^\d{2}\/\d{2}\/\d{4}$/ })).toBeVisible()

  // Phone width: the page reads in one column without horizontal scrolling.
  await page.setViewportSize({ width: 375, height: 812 })
  await page.goto(`/sites/${alias}/pages/${pageId}`)
  await expect(page.getByText(`Kế hoạch dân số ${marker}`)).toBeVisible({ timeout: 20_000 })
  await noHorizontalScroll(page)
})

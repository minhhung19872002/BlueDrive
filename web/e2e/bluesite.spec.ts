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

async function screenReaderTree(page: Page) {
  // What a screen reader reads: one main landmark, one tab stop per control (no button inside a link), no English icon names
  // ("edit Sửa") in front of the labels, the site's name read once in its header.
  const issues = await page.evaluate(() => {
    const bad: string[] = []
    const mains = document.querySelectorAll('main, [role=main]').length
    if (mains !== 1) bad.push(`${mains} main landmarks`)
    document.querySelectorAll('a button, button a, a a, button button').forEach((el) => bad.push(`nested control: ${el.outerHTML.slice(0, 100)}`))
    document.querySelectorAll('.anticon[role=img]:not([aria-hidden])').forEach((icon) => {
      const label = icon.getAttribute('aria-label')
      const control = icon.closest('button, a, [role=menuitem], [role=button]')
      const named = control && ((control.getAttribute('aria-label') ?? '').trim() || (control.textContent ?? '').trim())
      if (label && icon.classList.contains(`anticon-${label}`) && named) bad.push(`icon name "${label}" read before "${named}"`)
    })
    const header = document.querySelector('.bs-header')
    if (header) {
      const visibleLinks = [...header.querySelectorAll('a[href]')].filter((a) => a.getAttribute('aria-hidden') !== 'true' && a.getAttribute('tabindex') !== '-1')
      const hrefs = visibleLinks.map((a) => a.getAttribute('href'))
      if (new Set(hrefs).size !== hrefs.length) bad.push(`duplicate header links: ${hrefs.join(', ')}`)
    }
    return bad
  })
  expect(issues, 'screen reader tree').toEqual([])
}

test('BlueSite: page editor by keyboard only, screen reader tree', async ({ page }) => {
  test.setTimeout(120_000)
  const { request, headers } = await api(page)
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2k${Date.now().toString(36)}`
  const alias = `e2e-${marker}`
  expect((await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `E2E keyboard ${marker}`, alias, privacy: 'private', language: 'vi', timeZone: 'Asia/Ho_Chi_Minh' },
  })).ok()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }
  const pageId = ((await (await request.post(`/api/v1/sites/${site.id}/pages`, { headers, data: { title: `Bàn phím ${marker}`, layout: 'article' } })).json()) as { id: string }).id

  await page.goto(`/sites/${alias}/pages/${pageId}?edit=1`)
  const addBlock = page.getByRole('button', { name: /^(thêm khối|add a web part)$/i }).last()
  await expect(addBlock).toBeVisible({ timeout: 20_000 })
  await screenReaderTree(page)

  // "+" → the picker's search field has the focus; the filter ignores accents; Tab, Enter adds the web part.
  await addBlock.focus()
  await page.keyboard.press('Enter')
  const search = page.getByRole('dialog', { name: /thêm khối|add a web part/i }).getByRole('textbox')
  await expect(search).toBeFocused()
  const vi = (await page.evaluate(() => document.documentElement.lang)).startsWith('vi')
  await page.keyboard.type(vi ? 'ngan cach' : 'divider')
  await page.keyboard.press('Tab')
  await page.keyboard.press('Enter')
  // The new web part has the focus (the property pane opens beside it without taking it).
  const part = page.getByRole('group', { name: /ngăn cách|divider/i })
  await expect(part).toBeFocused()
  // Tab → its toolbar; "Properties" → into the pane; Escape → back on the web part.
  await page.keyboard.press('Tab')
  await expect(page.getByRole('button', { name: /^(thuộc tính|properties)$/i })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect.poll(() => page.evaluate(() => !!document.activeElement?.closest('.bs-pane'))).toBe(true)
  await page.keyboard.press('Escape')
  await expect(part).toBeFocused()
  // Escape in the picker gives the focus back to its "+" button.
  await addBlock.focus()
  await page.keyboard.press('Enter')
  await expect(search).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(addBlock).toBeFocused()
  await screenReaderTree(page)
})

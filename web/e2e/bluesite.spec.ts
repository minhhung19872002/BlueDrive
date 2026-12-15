import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { CSRF } from './blueid'

/**
 * BlueSite end to end (Phase 12): a site with a published page, the site search box and results, site analytics, the admin center,
 * and basic accessibility checks (names of controls, alternative text, no horizontal scroll at 375 px).
 * Needs the BlueSite licence enabled on the server (`bluesite.enabled`) — the test turns it on through the settings API.
 */

/** API calls with the page's session cookie (the web's own way: cookie + CSRF header). */
async function api(page: Page): Promise<{ request: APIRequestContext; headers: Record<string, string> }> {
  await page.goto('/')
  return { request: page.request, headers: { ...CSRF, 'Content-Type': 'application/json' } }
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
        // A control inside its <label> takes the label's text as its name (AntD Segmented, Radio, Checkbox).
        + (e.tagName === 'INPUT' ? (e.closest('label')?.textContent ?? '').trim() : '')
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

  // Page commands: QR code (SP-081) and "Thêm trang vào điều hướng" (SP-078) — the site navigation then links to the page.
  await page.getByRole('button', { name: 'Thêm' }).first().click()
  await page.getByRole('menuitem', { name: 'Mã QR' }).click()
  const qr = page.getByRole('dialog').filter({ hasText: 'Mã QR' })
  await expect(qr.locator('canvas')).toBeVisible()
  await expect(qr.getByText(`/sites/${alias}/pages/${pageId}`)).toBeVisible()
  await qr.getByRole('button', { name: 'Close' }).or(qr.getByRole('button', { name: 'Đóng' })).first().click()
  await page.getByRole('button', { name: 'Thêm' }).first().click()
  await Promise.all([
    page.waitForResponse((r) => r.url().includes(`/api/v1/sites/${site.id}/navigation`) && r.request().method() === 'PUT' && r.ok()),
    page.getByRole('menuitem', { name: 'Thêm trang vào điều hướng' }).click(),
  ])
  const nav = await (await request.get(`/api/v1/sites/${site.id}/navigation`, { headers, params: { area: 'site' } })).json()
  expect((nav as { targetKind: string; targetId: string }[]).some((n) => n.targetKind === 'page' && n.targetId === pageId)).toBeTruthy()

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
  // The owner manages permissions: the "shared with external users" table (S-901), empty for a new site.
  await expect(page.getByText(/chia sẻ với người ngoài|shared with external users/i).first()).toBeVisible()
  await expect(page.getByText(/không có gì của site được chia sẻ|nothing of this site is shared/i)).toBeVisible()
  await controlsHaveNames(page)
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
  // Tab → the search field's clear button (a named button since AntD 6), Tab → the first web part found.
  await page.keyboard.press('Tab')
  await expect(page.getByRole('dialog', { name: /thêm khối|add a web part/i }).getByRole('button', { name: vi ? 'Xóa' : 'Clear' })).toBeFocused()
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
  // Escape in the picker gives the focus back to its "+" button. (The first picker must be gone: closing is animated, and another "+" opens
  // a picker of its own, so two search fields would match.)
  await expect(page.getByRole('dialog', { name: /thêm khối|add a web part/i })).toHaveCount(0)
  await addBlock.focus()
  await page.keyboard.press('Enter')
  await expect(search).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(addBlock).toBeFocused()
  await screenReaderTree(page)
})

test('BlueSite: two editors write the same page together (Phase 11)', async ({ page, browser, baseURL }) => {
  test.setTimeout(150_000)
  const { request, headers } = await api(page)
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2c${Date.now().toString(36)}`
  const alias = `e2e-${marker}`
  expect((await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `E2E co-authoring ${marker}`, alias, privacy: 'private', language: 'vi', timeZone: 'Asia/Ho_Chi_Minh' },
  })).ok()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }
  const pageId = ((await (await request.post(`/api/v1/sites/${site.id}/pages`, { headers, data: { title: `Soạn chung ${marker}`, layout: 'article' } })).json()) as { id: string }).id
  const content = {
    schemaVersion: 1,
    sections: [{ id: 's1', layout: 'one', columns: [{ webParts: [{ id: 'w1', type: 'text', props: { html: '<p>Mở đầu.</p>' } }] }] }],
  }
  expect((await request.put(`/api/v1/pages/${pageId}/content`, { headers, data: { content } })).ok()).toBeTruthy()
  expect((await request.post(`/api/v1/pages/${pageId}/save-draft`, { headers, data: {} })).ok()).toBeTruthy()

  // Two editors (two browsers of the same administrator: two editing sessions) open the page at the same time.
  const other = await browser.newContext({ storageState: 'e2e/.auth/admin.json', baseURL, locale: 'vi-VN', viewport: { width: 1440, height: 900 }, ignoreHTTPSErrors: true })
  const second = await other.newPage()
  const url = `/sites/${alias}/pages/${pageId}?edit=1`
  await Promise.all([page.goto(url), second.goto(url)])
  const textOf = (p: Page) => p.locator('.bs-rte-editing').first()
  await expect(textOf(page)).toContainText('Mở đầu.', { timeout: 30_000 })
  await expect(textOf(second)).toContainText('Mở đầu.', { timeout: 30_000 })
  // Each sees the other is here.
  await expect(page.getByText(/đang sửa cùng|editing with/i)).toBeVisible({ timeout: 20_000 })
  await expect(second.getByText(/đang sửa cùng|editing with/i)).toBeVisible({ timeout: 20_000 })

  // Both type in the same paragraph at the same moment: both keep their words (merged, not overwritten).
  const typeAtEnd = async (p: Page, words: string) => {
    await textOf(p).click()
    await p.keyboard.press('End')
    await p.keyboard.type(words, { delay: 30 })
  }
  await Promise.all([typeAtEnd(page, ' Một'), typeAtEnd(second, ' Hai')])
  for (const p of [page, second]) {
    await expect(textOf(p)).toContainText('Một', { timeout: 15_000 })
    await expect(textOf(p)).toContainText('Hai', { timeout: 15_000 })
  }
  // Same text in both (the other editor's caret and name tag left out).
  const plainText = (p: Page) => textOf(p).evaluate((el) => {
    const copy = el.cloneNode(true) as HTMLElement
    copy.querySelectorAll('.collaboration-carets__caret').forEach((c) => c.remove())
    return copy.textContent
  })
  await expect.poll(async () => (await plainText(page)) === (await plainText(second)), { timeout: 15_000 }).toBe(true)

  // A web part one adds appears for the other; the title follows too.
  const addBlock = second.getByRole('button', { name: /^(thêm khối|add a web part)$/i }).last()
  await addBlock.click()
  await second.getByRole('dialog', { name: /thêm khối|add a web part/i }).getByRole('textbox').fill('ngan cach')
  await second.locator('.bs-toolbox-item').first().click()
  await expect(page.getByRole('group', { name: /ngăn cách|divider/i })).toBeVisible({ timeout: 15_000 })
  const title = page.getByRole('textbox', { name: /tiêu đề trang|page title/i })
  await title.click()
  await page.keyboard.press('End')
  await page.keyboard.type(' (bản chung)')
  await expect(second.getByRole('textbox', { name: /tiêu đề trang|page title/i })).toHaveValue(/\(bản chung\)$/, { timeout: 15_000 })

  // The auto-saved working copy holds everyone's changes.
  await expect.poll(async () => {
    const saved = await (await request.get(`/api/v1/pages/${pageId}?mode=edit`, { headers })).json() as { content: unknown; summary: { title: string } }
    const text = JSON.stringify(saved.content)
    return text.includes('Một') && text.includes('Hai') && text.includes('divider') && saved.summary.title.endsWith('(bản chung)')
  }, { timeout: 30_000 }).toBe(true)

  // Discarding the changes starts the session again for both: the other editor is told and sees the last draft.
  await page.getByRole('button', { name: /^(bỏ thay đổi|discard changes)$/i }).click()
  await page.getByRole('dialog').getByRole('button', { name: /ok|đồng ý/i }).click()
  await expect(second.getByText(/trang đã được tải lại|page was reloaded/i)).toBeVisible({ timeout: 20_000 })
  await expect(textOf(second)).not.toContainText('Một', { timeout: 15_000 })
  await expect(textOf(second)).toContainText('Mở đầu.')
  await other.close()
})

test('BlueSite: events, sites and news parts roll up the site hub', async ({ page }) => {
  test.setTimeout(120_000)
  const { request, headers } = await api(page)
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2e${Date.now().toString(36)}`
  async function site(kind: string) {
    const alias = `e2e-${kind}-${marker}`
    const created = await request.post('/api/v1/sites', {
      headers, data: { type: 'team', title: `E2E ${kind} ${marker}`, alias, privacy: 'private', language: 'vi', timeZone: 'Asia/Ho_Chi_Minh' },
    })
    expect(created.ok(), await created.text()).toBeTruthy()
    return { alias, id: ((await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }).id }
  }
  const hub = await site('hub')
  const member = await site('member')
  expect((await request.put(`/api/v1/sites/${hub.id}/hub-registration`, { headers, data: { on: true } })).status()).toBe(204)
  expect((await request.put(`/api/v1/sites/${member.id}/hub`, { headers, data: { hubId: hub.id } })).status()).toBe(204)
  const listId = ((await (await request.post(`/api/v1/sites/${member.id}/lists`, { headers, data: { title: 'Lịch', template: 'events' } })).json()) as { id: string }).id
  const start = new Date(Date.now() + 3 * 86_400_000)
  const item = await request.post(`/api/v1/lists/${listId}/items`, {
    headers, data: { values: { title: `Hội thảo ${marker}`, start: start.toISOString(), end: new Date(start.getTime() + 3_600_000).toISOString() } },
  })
  expect(item.ok(), await item.text()).toBeTruthy()

  // A news post of the member site.
  const newsId = ((await (await request.post(`/api/v1/sites/${member.id}/pages`, { headers, data: { title: `Tin thành viên ${marker}`, layout: 'article', isNews: true } })).json()) as { id: string }).id
  expect((await request.post(`/api/v1/pages/${newsId}/checkout`, { headers })).ok()).toBeTruthy()
  expect((await request.post(`/api/v1/pages/${newsId}/publish`, { headers, data: { comment: 'e2e' } })).ok()).toBeTruthy()

  // A page of the hub site with events, sites and news parts reading the hub.
  const pageId = ((await (await request.post(`/api/v1/sites/${hub.id}/pages`, { headers, data: { title: `Lịch khối ${marker}`, layout: 'article' } })).json()) as { id: string }).id
  expect((await request.post(`/api/v1/pages/${pageId}/checkout`, { headers })).ok()).toBeTruthy()
  const content = {
    schemaVersion: 1,
    titleArea: { style: 'plain', showAuthor: false, showPublishedDate: false },
    sections: [{ id: 's1', layout: 'one', columns: [{ webParts: [
      { id: 'w1', type: 'events', props: { source: 'hub', layout: 'cards', count: 4, title: `Sự kiện ${marker}` } },
      { id: 'w2', type: 'sites', props: { source: 'hub', layout: 'cards', count: 6, title: `Site trong hub ${marker}` } },
      { id: 'w3', type: 'news', props: { source: 'hub', layout: 'filmstrip', count: 8, title: `Tin khối ${marker}` } },
      { id: 'w4', type: 'news', props: { source: 'site', layout: 'filmstrip', count: 4, title: `Tin ghim ${marker}`, pinnedIds: [newsId] } },
      { id: 'w5', type: 'news', props: { source: 'hub', layout: 'filmstrip', count: 4, title: `Tin lọc ${marker}`, search: `thanh vien ${marker}`, withinDays: 7 } },
    ] }] }],
  }
  const saved = await request.put(`/api/v1/pages/${pageId}/content`, { headers, data: { content } })
  expect(saved.ok(), await saved.text()).toBeTruthy()
  expect((await request.post(`/api/v1/pages/${pageId}/publish`, { headers, data: { comment: 'e2e' } })).ok()).toBeTruthy()

  await page.goto(`/sites/${hub.alias}/pages/${pageId}`)
  await expect(page.getByRole('heading', { name: `Sự kiện ${marker}` })).toBeVisible({ timeout: 20_000 })
  const link = page.getByRole('link', { name: `Hội thảo ${marker}` })
  await expect(link).toBeVisible()
  await expect(link).toHaveAttribute('href', new RegExp(`/sites/${member.alias}/lists/${listId}[?]item=`))
  // The sites part lists the hub's sites.
  await expect(page.getByRole('link', { name: new RegExp(`E2E member ${marker}`) })).toHaveAttribute('href', `/sites/${member.alias}`)
  // The news part as a filmstrip: a named region the keyboard reaches, holding the member site's post.
  const strip = page.getByRole('region', { name: `Tin khối ${marker}` })
  await expect(strip.getByRole('heading', { name: `Tin thành viên ${marker}` })).toBeVisible()
  await strip.focus()
  await expect(strip).toBeFocused()
  // A part of the hub site's own news shows the member site's post because it is pinned.
  await expect(page.getByRole('region', { name: `Tin ghim ${marker}` }).getByRole('heading', { name: `Tin thành viên ${marker}` })).toBeVisible()
  // Filtered by title words typed without accents, published this week.
  await expect(page.getByRole('region', { name: `Tin lọc ${marker}` }).getByRole('heading', { name: `Tin thành viên ${marker}` })).toBeVisible()
  await controlsHaveNames(page)
})

test('BlueSite: the site title in a translation language (S-208)', async ({ page }) => {
  test.setTimeout(90_000)
  const { request, headers } = await api(page)
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2e${Date.now().toString(36)}`
  const alias = `e2e-title-${marker}`
  const created = await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `Title ${marker}`, alias, privacy: 'private', language: 'en', timeZone: 'Asia/Ho_Chi_Minh' },
  })
  expect(created.ok(), await created.text()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string; regional: unknown }
  const set = await request.put(`/api/v1/sites/${site.id}/regional`, {
    headers, data: { regional: site.regional, languages: { default: 'en', translations: ['vi'], titles: { vi: `Tên ${marker}` } } },
  })
  expect(set.ok(), await set.text()).toBeTruthy()

  // The interface is in Vietnamese (playwright.config locale vi-VN): the header shows the Vietnamese title.
  const vi = (await page.evaluate(() => document.documentElement.lang)).startsWith('vi')
  await page.goto(`/sites/${alias}`)
  const own = vi ? `Tên ${marker}` : `Title ${marker}`
  await expect(page.locator('.bs-title')).toHaveText(own, { timeout: 20_000 })

  // The owner changes it on the regional settings tab.
  await page.goto(`/sites/${alias}/settings?tab=regional`)
  const field = page.getByLabel(vi ? /tên site bằng/i : /site title in/i)
  await expect(field).toHaveValue(`Tên ${marker}`)
  await field.fill(`Tên mới ${marker}`)
  await page.getByRole('button', { name: /^(lưu|save)$/i }).click()
  await expect.poll(async () => ((await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site.languages.titles?.vi as string | undefined))
    .toBe(`Tên mới ${marker}`)
})

test('BlueSite: a private draft page is marked and its own (S-201)', async ({ page }) => {
  test.setTimeout(90_000)
  const { request, headers } = await api(page)
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2e${Date.now().toString(36)}`
  const alias = `e2e-private-${marker}`
  const created = await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `Private ${marker}`, alias, privacy: 'private', language: 'en', timeZone: 'Asia/Ho_Chi_Minh' },
  })
  expect(created.ok(), await created.text()).toBeTruthy()

  await page.goto(`/sites/${alias}/pages`)
  await page.getByRole('button', { name: /^(trang mới|new page)$/i }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('textbox', { name: /tiêu đề trang|page title/i }).fill(`Idea ${marker}`)
  const toggle = dialog.getByRole('switch', { name: /bản nháp riêng tư|private draft/i })
  await expect(toggle).not.toBeChecked()
  await toggle.click()
  await dialog.getByRole('button', { name: /^(ok|đồng ý|tạo|create)$/i }).click()
  await expect(page).toHaveURL(/\/pages\/[0-9a-f-]+\?edit=1/, { timeout: 20_000 })
  const id = /\/pages\/([0-9a-f-]+)/.exec(page.url())![1]
  expect((await (await request.get(`/api/v1/pages/${id}?mode=edit`, { headers })).json()).summary.privateDraft).toBe(true)

  await page.goto(`/sites/${alias}/pages`)
  const row = page.getByRole('row', { name: new RegExp(`Idea ${marker}`) })
  await expect(row.getByText(/bản nháp riêng tư|private draft/i)).toBeVisible({ timeout: 20_000 })
})

test('BlueSite: a list view sorts by a second column (S-403)', async ({ page }) => {
  test.setTimeout(90_000)
  const { request, headers } = await api(page)
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2e${Date.now().toString(36)}`
  const alias = `e2e-sort-${marker}`
  const created = await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `Sort ${marker}`, alias, privacy: 'private', language: 'en', timeZone: 'Asia/Ho_Chi_Minh' },
  })
  expect(created.ok(), await created.text()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }
  const listId = ((await (await request.post(`/api/v1/sites/${site.id}/lists`, { headers, data: { title: 'Tasks', template: 'custom' } })).json()) as { id: string }).id
  for (const column of [{ name: 'Status', type: 'choice', choices: ['Open', 'Done'] }, { name: 'Points', type: 'number' }])
    expect((await request.post(`/api/v1/lists/${listId}/columns`, { headers, data: column })).ok()).toBeTruthy()
  for (const [title, status, points] of [['A', 'Open', 1], ['B', 'Done', 5], ['C', 'Open', 7], ['E', 'Done', 3]] as const)
    expect((await request.post(`/api/v1/lists/${listId}/items`, { headers, data: { values: { title: `${title}-${marker}`, status, points } } })).ok()).toBeTruthy()
  const view = await request.post(`/api/v1/lists/${listId}/views`, {
    headers, data: { name: 'By status', kind: 'list', personal: false, isDefault: true, columns: ['title', 'status', 'points'], sortBy: 'status', sortDescending: false },
  })
  expect(view.ok(), await view.text()).toBeTruthy()

  const order = async () => (await page.locator('table.bs-grid tbody tr').allInnerTexts()).map((r) => /([A-Z])-e2e/.exec(r)?.[1]).filter(Boolean).join('')
  await page.goto(`/sites/${alias}/lists/${listId}`)
  await expect.poll(order, { timeout: 20_000 }).toMatch(/^[BE]{2}[AC]{2}$/)

  // Then by points, descending.
  await page.getByRole('button', { name: /sửa dạng xem|edit view/i }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('combobox', { name: /rồi sắp theo|then sort by/i }).click()
  await page.locator('.ant-select-dropdown:visible').getByText('Points', { exact: true }).click()
  await dialog.getByRole('combobox', { name: /chiều của cột sắp thứ hai|direction of the second sort/i }).click()
  await page.locator('.ant-select-dropdown:visible').getByText('↓', { exact: true }).click()
  await dialog.getByRole('button', { name: /^(lưu|save)$/i }).click()
  await expect(dialog).toHaveCount(0)
  await expect.poll(order, { timeout: 20_000 }).toBe('BECA')
  const saved = ((await (await request.get(`/api/v1/lists/${listId}/views`, { headers })).json()) as { name: string; sortBy2?: string; sortDescending2?: boolean }[])
    .find((v) => v.name === 'By status')
  expect(saved).toMatchObject({ sortBy2: 'points', sortDescending2: true })
})

test('BlueSite: a content type with a calculated column (S-601)', async ({ page }) => {
  test.setTimeout(90_000)
  const { request, headers } = await api(page)
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2e${Date.now().toString(36)}`
  const alias = `e2e-ct-${marker}`
  const created = await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `Types ${marker}`, alias, privacy: 'private', language: 'en', timeZone: 'Asia/Ho_Chi_Minh' },
  })
  expect(created.ok(), await created.text()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }

  await page.goto(`/sites/${alias}/settings?tab=types`)
  await page.getByRole('button', { name: /thêm kiểu nội dung|add a content type/i }).click()
  const dialog = page.getByRole('dialog')
  // The type's name first, then each column's name (same label).
  const names = dialog.getByRole('textbox', { name: /^(tên|name)$/i })
  await names.nth(0).fill(`Order ${marker}`)
  // By keyboard (the option list is virtual: options far down are not rendered yet): arrow down to the option, then Enter.
  // Positions in the column type list (ContentTypesScreen CT_TYPES): number 2, calculated 11; a new column starts on text (0).
  const pick = async (index: number, name: RegExp, option: string, steps: number) => {
    const box = dialog.getByRole('combobox', { name }).nth(index)
    await box.click()
    for (let i = 0; i < steps; i++) await box.press('ArrowDown')
    await box.press('Enter')
    await expect(box.locator('xpath=ancestor::*[contains(@class,"ant-select")][1]')).toContainText(option)
  }
  await dialog.getByRole('button', { name: /thêm cột|add column/i }).click()
  await names.nth(1).fill('Qty')
  await dialog.getByRole('textbox', { name: 'key' }).nth(0).fill('qty')
  await pick(0, /^(kiểu|type)$/i, (await page.evaluate(() => document.documentElement.lang)).startsWith('vi') ? 'Số' : 'Number', 2)
  await dialog.getByRole('button', { name: /thêm cột|add column/i }).click()
  await names.nth(2).fill('Double')
  await dialog.getByRole('textbox', { name: 'key' }).nth(1).fill('double')
  await pick(1, /^(kiểu|type)$/i, (await page.evaluate(() => document.documentElement.lang)).startsWith('vi') ? 'Tính toán' : 'Calculated', 11)
  await dialog.getByRole('textbox', { name: /công thức|formula/i }).fill('=[qty]*2')
  await expect(dialog.getByRole('combobox', { name: /kiểu kết quả|result type/i })).toBeVisible()
  await controlsHaveNames(page)
  await dialog.getByRole('button', { name: /^(ok|đồng ý)$/i }).click()
  await expect(dialog).toHaveCount(0)

  await expect.poll(async () => {
    const types = (await (await request.get(`/api/v1/content-types?siteId=${site.id}`, { headers })).json()) as { name: string; columns: { key: string; formula?: string; resultType?: string }[] }[]
    return types.find((x) => x.name === `Order ${marker}`)?.columns.find((c) => c.key === 'double')
  }, { timeout: 15_000 }).toMatchObject({ formula: '=[qty]*2', resultType: 'number' })
})

test('BlueSite: a site locked "no access" sends its visits to the organisation\'s address (S-113)', async ({ page }) => {
  test.setTimeout(90_000)
  const { request, headers } = await api(page)
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2e${Date.now().toString(36)}`
  const alias = `e2e-lock-${marker}`
  const created = await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `Locked ${marker}`, alias, privacy: 'private', language: 'en', timeZone: 'Asia/Ho_Chi_Minh' },
  })
  expect(created.ok(), await created.text()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }
  // The target page is answered here: nothing leaves the test machine.
  const target = `https://locked.example.test/${marker}`
  await page.route('https://locked.example.test/**', (r) => r.fulfill({ status: 200, contentType: 'text/html', body: '<title>Moved</title><h1>Site moved</h1>' }))
  expect((await request.post(`/api/v1/sites/${site.id}/lock`, { headers, data: { state: 'no_access' } })).ok()).toBeTruthy()
  try {
    // Without an address: the lock page.
    await page.goto(`/sites/${alias}`)
    await expect(page.getByText(/site đang bị khoá|site is locked/i).first()).toBeVisible({ timeout: 20_000 })
    expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.no_access_redirect_url': target } })).ok()).toBeTruthy()
    await page.goto(`/sites/${alias}`)
    await expect(page).toHaveURL(target, { timeout: 20_000 })
    await expect(page.getByRole('heading', { name: 'Site moved' })).toBeVisible()
  } finally {
    await request.put('/api/v1/settings', { headers, data: { 'bluesite.no_access_redirect_url': '' } })
    await request.post(`/api/v1/sites/${site.id}/lock`, { headers, data: { state: 'none' } })
  }
})

test('BlueSite: quick stats as a bar and a pie chart (S-317)', async ({ page }) => {
  test.setTimeout(90_000)
  const { request, headers } = await api(page)
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2e${Date.now().toString(36)}`
  const alias = `e2e-chart-${marker}`
  const created = await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `Chart ${marker}`, alias, privacy: 'private', language: 'en', timeZone: 'Asia/Ho_Chi_Minh' },
  })
  expect(created.ok(), await created.text()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }
  const listId = ((await (await request.post(`/api/v1/sites/${site.id}/lists`, { headers, data: { title: 'Tasks', template: 'custom' } })).json()) as { id: string }).id
  expect((await request.post(`/api/v1/lists/${listId}/columns`, { headers, data: { name: 'Status', type: 'choice', choices: ['Open', 'Done', 'Waiting'] } })).ok()).toBeTruthy()
  for (const [i, status] of ['Open', 'Open', 'Open', 'Done', 'Done', 'Waiting'].entries())
    expect((await request.post(`/api/v1/lists/${listId}/items`, { headers, data: { values: { title: `Task ${i}`, status } } })).ok()).toBeTruthy()

  const pageId = ((await (await request.post(`/api/v1/sites/${site.id}/pages`, { headers, data: { title: `Charts ${marker}`, layout: 'article' } })).json()) as { id: string }).id
  expect((await request.post(`/api/v1/pages/${pageId}/checkout`, { headers })).ok()).toBeTruthy()
  const content = {
    schemaVersion: 1,
    titleArea: { style: 'plain', showAuthor: false, showPublishedDate: false },
    sections: [{ id: 's1', layout: 'two', columns: [
      { webParts: [{ id: 'w1', type: 'quickStats', props: { listId, groupBy: 'status', display: 'bar', title: `Bars ${marker}` } }] },
      { webParts: [{ id: 'w2', type: 'quickStats', props: { listId, groupBy: 'status', display: 'pie', title: `Pie ${marker}` } }] },
    ] }],
  }
  const saved = await request.put(`/api/v1/pages/${pageId}/content`, { headers, data: { content } })
  expect(saved.ok(), await saved.text()).toBeTruthy()
  expect((await request.post(`/api/v1/pages/${pageId}/publish`, { headers, data: { comment: 'e2e' } })).ok()).toBeTruthy()

  await page.goto(`/sites/${alias}/pages/${pageId}`)
  await expect(page.getByRole('heading', { name: `Bars ${marker}` })).toBeVisible({ timeout: 20_000 })
  // Two charts (one per part), named for screen readers, with the counts still written out as numbers.
  const charts = page.getByRole('img', { name: /số đếm theo giá trị|counts per value/i })
  await expect(charts).toHaveCount(2, { timeout: 20_000 })
  await expect(charts.nth(0).locator('.recharts-bar-rectangle')).toHaveCount(3)
  await expect(charts.nth(1).locator('.recharts-pie-sector')).toHaveCount(3)
  await expect(charts.nth(1).getByText('Waiting')).toBeVisible()
  await expect(page.locator('.ant-statistic-content-value').filter({ hasText: /^3$/ }).first()).toBeVisible()
  await page.screenshot({ path: test.info().outputPath('charts.png'), fullPage: true })
})

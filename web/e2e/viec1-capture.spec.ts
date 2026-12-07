import { expect, test, type Page } from '@playwright/test'
import { CSRF } from './blueid'

/**
 * Việc 1 (docs/viec1-doi-chieu-that.md): screenshots of the BlueSite side of wave 1 (S-201…S-207), to put beside the same steps on the
 * SharePoint test site. Skipped unless CAPTURE_DIR is set: `CAPTURE_DIR=<folder> npx playwright test e2e/viec1-capture.spec.ts --project=desktop`.
 * Each shot is soft: one missing control does not stop the others.
 */
const dir = process.env.CAPTURE_DIR

test.skip(!dir, 'set CAPTURE_DIR to capture')

async function shot(page: Page, name: string, step: () => Promise<void>) {
  // A control that is not there fails the shot quickly, not the whole capture.
  page.setDefaultTimeout(8_000)
  try {
    await step()
    await page.waitForTimeout(400)
    await page.screenshot({ path: `${dir}/${name}.png` })
  } catch (e) {
    console.log(`${name}: skipped (${(e as Error).message.split('\n')[0]})`)
  }
}

test('Việc 1 wave 1: BlueSite pages', async ({ page }) => {
  test.setTimeout(240_000)
  await page.goto('/')
  const headers = { ...CSRF, 'Content-Type': 'application/json' }
  const request = page.request
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = Date.now().toString(36)
  const alias = `viec1-${marker}`
  expect((await request.post('/api/v1/sites', {
    headers, data: { type: 'communication', title: `Đối chiếu ${marker}`, alias, privacy: 'private', language: 'vi', timeZone: 'Asia/Ho_Chi_Minh' },
  })).ok()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }

  // S-201: a new page from blank, in the editor.
  const blank = ((await (await request.post(`/api/v1/sites/${site.id}/pages`, { headers, data: { title: 'Trang trống', layout: 'article' } })).json()) as { id: string }).id
  const addBlock = page.getByRole('button', { name: /^(thêm khối|add a web part)$/i }).last()
  await shot(page, 'S-201-bs-1-new-page', async () => {
    await page.goto(`/sites/${alias}/pages/${blank}?edit=1`)
    await expect(addBlock).toBeVisible({ timeout: 20_000 })
  })
  // S-204: the web part picker.
  await shot(page, 'S-204-bs-1-picker', async () => {
    await addBlock.click()
    await expect(page.getByRole('dialog', { name: /thêm khối|add a web part/i })).toBeVisible()
  })
  await page.keyboard.press('Escape')

  // S-202/S-203: a page with title area, several section layouts and backgrounds.
  const full = ((await (await request.post(`/api/v1/sites/${site.id}/pages`, { headers, data: { title: 'Kế hoạch quý', layout: 'article' } })).json()) as { id: string }).id
  expect((await request.post(`/api/v1/pages/${full}/checkout`, { headers })).ok()).toBeTruthy()
  const text = (id: string, html: string) => ({ id, type: 'text', props: { html } })
  const content = {
    schemaVersion: 1,
    titleArea: { style: 'plain', showAuthor: true, showPublishedDate: true },
    sections: [
      { id: 's1', layout: 'one', columns: [{ webParts: [text('w1', '<h2>Mục tiêu</h2><p>Ba kết quả chính của quý.</p>')] }] },
      { id: 's2', layout: 'two', columns: [{ webParts: [text('w2', '<p>Cột trái</p>')] }, { webParts: [text('w3', '<p>Cột phải</p>')] }] },
      { id: 's3', layout: 'three', columns: [{ webParts: [text('w4', '<p>Một</p>')] }, { webParts: [text('w5', '<p>Hai</p>')] }, { webParts: [text('w6', '<p>Ba</p>')] }] },
    ],
  }
  expect((await request.put(`/api/v1/pages/${full}/content`, { headers, data: { content } })).ok()).toBeTruthy()
  await shot(page, 'S-203-bs-1-sections-edit', async () => {
    await page.goto(`/sites/${alias}/pages/${full}?edit=1`)
    await expect(page.getByText('Cột phải')).toBeVisible({ timeout: 20_000 })
  })
  await shot(page, 'S-202-bs-1-title-area', async () => {
    await page.getByText('Kế hoạch quý').first().click()
  })
  await shot(page, 'S-203-bs-2-section-tools', async () => {
    await page.getByText('Cột trái').click()
    await page.getByText('Cột trái').hover()
  })

  // S-205: publish, edit again, versions.
  expect((await request.post(`/api/v1/pages/${full}/publish`, { headers, data: { comment: 'Lần 1' } })).ok()).toBeTruthy()
  await shot(page, 'S-205-bs-1-published', async () => {
    await page.goto(`/sites/${alias}/pages/${full}`)
    await expect(page.getByText('Cột phải')).toBeVisible({ timeout: 20_000 })
  })
  await shot(page, 'S-207-bs-1-page-actions', async () => {
    await page.getByRole('button', { name: /^(thêm|more|…|\.\.\.)$/i }).first().click()
  })
  await page.keyboard.press('Escape')
  await shot(page, 'S-205-bs-2-versions', async () => {
    await page.getByRole('button', { name: /lịch sử phiên bản|version history|phiên bản|versions/i }).first().click()
  })
  await page.keyboard.press('Escape')
  await shot(page, 'S-207-bs-2-site-pages', async () => {
    await page.goto(`/sites/${alias}/pages`)
    await expect(page.getByText('Kế hoạch quý')).toBeVisible({ timeout: 20_000 })
  })
})

/** Wave 2: each web part of S-301…S-313, S-318, S-321 added through the picker as an author would, with its property pane open. */
const WAVE2: [string, string][] = [
  ['S-301', 'text'], ['S-302', 'markdown'], ['S-303', 'code'], ['S-304', 'divider'], ['S-304', 'spacer'], ['S-305', 'toc'],
  ['S-306', 'banner'], ['S-306', 'button'], ['S-306', 'callToAction'], ['S-307', 'image'], ['S-308', 'imageGallery'], ['S-309', 'hero'],
  ['S-310', 'video'], ['S-311', 'embed'], ['S-312', 'fileViewer'], ['S-313', 'documentLibrary'], ['S-318', 'news'], ['S-321', 'quickLinks'],
]

test('Việc 1 wave 2: BlueSite web parts', async ({ page }) => {
  test.setTimeout(400_000)
  await page.goto('/')
  const headers = { ...CSRF, 'Content-Type': 'application/json' }
  const request = page.request
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const vi = (await page.evaluate(() => document.documentElement.lang)).startsWith('vi')
  const labels = (await import(vi ? '../src/locales/vi.sites.json' : '../src/locales/en.sites.json', { with: { type: 'json' } })).default.pages.webParts as Record<string, string>
  const marker = Date.now().toString(36)
  const alias = `viec1w2-${marker}`
  expect((await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `Khối ${marker}`, alias, privacy: 'private', language: 'vi', timeZone: 'Asia/Ho_Chi_Minh' },
  })).ok()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }
  for (const [row, type] of WAVE2) {
    // A fresh page per web part: the shot shows that web part alone with its pane.
    const id = ((await (await request.post(`/api/v1/sites/${site.id}/pages`, { headers, data: { title: `${row} ${type}`, layout: 'article' } })).json()) as { id: string }).id
    await page.goto(`/sites/${alias}/pages/${id}?edit=1`)
    const add = page.getByRole('button', { name: /^(thêm khối|add a web part)$/i }).last()
    await shot(page, `${row}-bs-${type}`, async () => {
      await expect(add).toBeVisible({ timeout: 20_000 })
      await add.click()
      const picker = page.getByRole('dialog', { name: /thêm khối|add a web part/i })
      await picker.getByRole('textbox').fill(labels[type])
      await picker.getByRole('button', { name: labels[type], exact: true }).first().click()
      await expect(picker).toBeHidden()
      await page.waitForTimeout(800)
    })
  }
})

/** Wave 3: lists (S-401…S-408) — the create choices, a list from the "Issues" template, its views, columns, item form and settings. */
test('Việc 1 wave 3: BlueSite lists', async ({ page }) => {
  test.setTimeout(240_000)
  await page.goto('/')
  const headers = { ...CSRF, 'Content-Type': 'application/json' }
  const request = page.request
  expect((await request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = Date.now().toString(36)
  const alias = `viec1w3-${marker}`
  expect((await request.post('/api/v1/sites', {
    headers, data: { type: 'team', title: `Danh sách ${marker}`, alias, privacy: 'private', language: 'vi', timeZone: 'Asia/Ho_Chi_Minh' },
  })).ok()).toBeTruthy()
  const site = (await (await request.get(`/api/v1/sites/by-alias/${alias}`, { headers })).json()).site as { id: string }

  await shot(page, 'S-401-bs-1-site-contents', async () => {
    await page.goto(`/sites/${alias}/contents`)
    await expect(page.getByRole('heading').first()).toBeVisible({ timeout: 20_000 })
  })
  await shot(page, 'S-401-bs-2-create-choices', async () => {
    await page.getByRole('button', { name: /danh sách mới|new list/i }).first().click()
    await expect(page.getByRole('dialog')).toBeVisible()
  })
  await page.keyboard.press('Escape')

  const created = await request.post(`/api/v1/sites/${site.id}/lists`, {
    headers, data: { title: 'Theo dõi vấn đề', description: null, template: 'issues', copyFromListId: null, showInNavigation: true },
  })
  expect(created.ok(), await created.text()).toBeTruthy()
  const listId = ((await created.json()) as { id: string }).id
  await shot(page, 'S-403-bs-1-list-view', async () => {
    await page.goto(`/sites/${alias}/lists/${listId}`)
    await expect(page.getByText('Theo dõi vấn đề').first()).toBeVisible({ timeout: 20_000 })
  })
  await shot(page, 'S-405-bs-1-new-item-form', async () => {
    await page.getByRole('button', { name: /^(mục mới|new item)$/i }).first().click()
    await expect(page.locator('.ant-drawer-section, .ant-modal-section, [role=dialog]').first()).toBeVisible()
  })
  await page.keyboard.press('Escape')
  await shot(page, 'S-403-bs-2-view-switcher', async () => {
    await page.getByRole('button', { name: /dạng xem|view|tất cả mục|all items/i }).first().click()
  })
  await page.keyboard.press('Escape')
  await shot(page, 'S-408-bs-1-export', async () => {
    await page.getByRole('button', { name: /xuất|export/i }).first().click()
  })
  await page.keyboard.press('Escape')
  await shot(page, 'S-402-bs-2-list-settings', async () => {
    await page.goto(`/sites/${alias}/lists/${listId}/settings`)
    await expect(page.getByText(/cột|columns/i).first()).toBeVisible({ timeout: 20_000 })
  })
})

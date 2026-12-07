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

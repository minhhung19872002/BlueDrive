import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

type Content = { sections: { columns: { webParts: { props: { html: string } }[] }[] }[] }

/** The text editor of a page in a live session: typing, formatting and undo reach the saved page (guards updates of the TipTap packages). */
test('text typed and formatted in a page is saved', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const errors: string[] = []
  page.on('pageerror', (e) => errors.push(e.message))
  const content = { schemaVersion: 1, sections: [{ id: 's1', layout: 'one', columns: [{ webParts: [{ id: 'alpha', type: 'text', props: { html: '<p>Start</p>' } }] }] }] }
  let last: Content | undefined
  await page.route(/\/api\/v1\/pages\/[^/]+\/live$/, (r) => r.fulfill({ json: { epoch: 1, updates: [], content, title: 'Text page' } }))
  await page.route(/\/api\/v1\/pages\/[^/]+\/live\/updates/, (r) => r.fulfill({ json: r.request().method() === 'GET' ? [] : { seq: 1, compact: false } }))
  await page.route(/\/api\/v1\/pages\/[^/]+\/content$/, (r) => {
    last = r.request().postDataJSON().content as Content
    return r.fulfill({ json: last })
  })
  await page.setViewportSize({ width: 1440, height: 1000 })
  await page.goto('/sites/alpha/pages/33333333-3333-4333-8333-333333333333?edit=1')
  await expect(page.locator('.bs-editor')).toBeVisible({ timeout: 30_000 })
  const html = () => last?.sections[0]?.columns[0]?.webParts[0]?.props.html ?? ''

  await page.locator('[data-wp-id="alpha"]').click()
  const text = page.locator('.bs-rte-editing')
  await text.click()
  await page.keyboard.press('Control+End')
  await page.keyboard.press('Enter')
  await page.keyboard.type('Tiếng Việt ')
  const toolbar = page.locator('.bs-rte-toolbar')
  await toolbar.getByRole('button', { name: 'Bold' }).click()
  await page.keyboard.type('bold')
  await toolbar.getByRole('button', { name: 'Bold' }).click()
  await page.keyboard.press('Enter')
  await toolbar.getByRole('button', { name: 'Bulleted list' }).click()
  await page.keyboard.type('item')
  await expect.poll(html, { timeout: 15_000 }).toMatch(/<p[^>]*>Start<\/p><p[^>]*>Tiếng Việt <strong>bold<\/strong><\/p><ul[^>]*><li[^>]*><p[^>]*>item<\/p><\/li><\/ul>/)

  await page.keyboard.press('Control+z')
  await expect.poll(html, { timeout: 15_000 }).not.toContain('item')
  expect(html()).toContain('Start')
  expect(errors).toEqual([])
})

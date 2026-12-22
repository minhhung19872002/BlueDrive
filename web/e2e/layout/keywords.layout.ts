import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

/** SP-242 — a tags column offers the organisation's keywords while typing, and still takes any other word. */
test('tags offer the keywords others used and take new words', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const asked: string[] = []
  await page.route(/\/api\/v1\/keywords/, (r) => {
    const q = new URL(r.request().url()).searchParams.get('q') ?? ''
    asked.push(q)
    // Matched without accents by the server: what it answers is shown as it is.
    return r.fulfill({ json: q === 'dau' ? ['Đấu thầu'] : [] })
  })
  let sent: Record<string, unknown> = {}
  await page.route(/\/api\/v1\/list-forms\/t1/, (r) => {
    if (r.request().method() === 'POST') {
      sent = r.request().postDataJSON() as Record<string, unknown>
      return r.fulfill({ json: { number: 7 } })
    }
    return r.fulfill({ json: { siteTitle: 'Site', listTitle: 'Contracts', layout: null, columns: [{ id: 'c', key: 'labels', name: 'Labels', type: 'tags', required: false, choices: [] }] } })
  })
  await page.goto('/forms/t1')
  const box = page.getByRole('combobox', { name: 'Labels' })
  await box.click()
  await box.pressSequentially('dau')
  await page.locator('.ant-select-item-option', { hasText: 'Đấu thầu' }).click()
  await box.pressSequentially('brand new')
  await page.keyboard.press('Enter')
  await page.keyboard.press('Escape')
  await page.locator('button[type=submit]').click()
  await expect(page.locator('.ant-result-success')).toBeVisible()
  expect(asked).toContain('dau')
  expect(JSON.stringify(sent)).toContain('["Đấu thầu","brand new"]')
})

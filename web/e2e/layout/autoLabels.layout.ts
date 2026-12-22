import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

/** OD-187 — a label with content rules: what the administrator picks is what is saved, and the list says which labels work by themselves. */
test('a label is told which content it is for', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const plain = { id: 'a1', name: 'Internal', color: '#1677ff', description: '', priority: 10, blockExternal: false, blockAnyoneLinks: true, viewOnlyOutsideSpace: false, watermark: false, blockSync: false, isActive: true, autoDetectors: [], autoKeywords: [], autoMinCount: 1 }
  await page.route(/\/api\/v1\/labels$/, (r) => r.fulfill({ json: [plain, { ...plain, id: 'a2', name: 'Personal data', autoDetectors: ['vn_citizen_id'] }] }))
  let saved: Record<string, unknown> | undefined
  await page.route(/\/api\/v1\/admin\/labels\/a1$/, (r) => {
    saved = r.request().postDataJSON()
    return r.fulfill({ status: 204 })
  })
  await page.goto('/admin/labels')
  await expect(page.getByRole('row', { name: /Personal data/ }).getByText('Applied automatically')).toBeVisible()
  const row = page.getByRole('row', { name: /Internal/ })
  await expect(row.getByText('Applied automatically')).toHaveCount(0)
  await row.getByRole('button').click()
  const dialog = page.getByRole('dialog')
  await dialog.getByLabel('Kinds of content').click()
  await page.getByTitle('Payment card number').click()
  await dialog.getByLabel('At least this many different values').fill('5')
  await dialog.getByLabel('Or any of these words and phrases').fill('salary table')
  await page.keyboard.press('Enter')
  await dialog.getByRole('button', { name: 'Save' }).click()
  await expect.poll(() => saved).toMatchObject({ autoDetectors: ['credit_card'], autoKeywords: ['salary table'], autoMinCount: 5, blockAnyoneLinks: true })
})

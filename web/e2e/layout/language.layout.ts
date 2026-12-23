import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

/** Names that come from the server (permission levels, columns of reports) follow the language as soon as it is changed, without a reload. */
test('changing the language asks the server again in that language', async ({ page }) => {
  await page.addInitScript(() => {
    if (!localStorage.getItem('bd.language')) localStorage.setItem('bd.language', 'en')
  })
  await mockApi(page)
  const asked: string[] = []
  page.on('request', (r) => {
    if (r.url().includes('/api/v1/notifications')) asked.push(r.headers()['accept-language'] ?? '')
  })
  await page.goto('/profile')
  await expect.poll(() => asked.length).toBeGreaterThan(0)
  expect(new Set(asked)).toEqual(new Set(['en']))
  await page.getByRole('combobox', { name: 'Language' }).click()
  await page.locator('.ant-select-item-option', { hasText: 'Tiếng Việt' }).click()
  await expect(page.locator('html')).toHaveAttribute('lang', 'vi')
  await expect.poll(() => asked.at(-1)).toBe('vi')
})

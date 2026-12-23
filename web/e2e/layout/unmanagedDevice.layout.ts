import { expect, test } from '@playwright/test'
import { me, mockApi } from './mockApi'

/** OD-086 — a device that is not the organisation's: kept out with a way to check it again, or told what does not work here. */
test('a device that is not managed is refused with a way to check it again', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.route(/\/api\/v1\/auth\/me$/, (r) =>
    r.fulfill({ status: 403, contentType: 'application/problem+json', json: { status: 403, detail: 'Your organization only allows access from its own devices.', code: 'unmanaged_device' } }))
  await page.goto('/')
  await expect(page.getByText('Your organization only allows access from its own devices.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Check this device again' })).toHaveAttribute('href', /\/api\/v1\/auth\/signin/)
  await expect(page.getByRole('link', { name: 'Sign out' })).toHaveAttribute('href', '/api/v1/auth/signout')
})

test('a device limited to the web is told so on every page', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.route(/\/api\/v1\/auth\/me$/, (r) => r.fulfill({ json: { ...me, webOnlyDevice: true } }))
  for (const path of ['/', '/shared']) {
    await page.goto(path)
    await expect(page.getByText("This device isn't managed by your organization.", { exact: false })).toBeVisible()
  }
})

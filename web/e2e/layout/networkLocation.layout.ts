import { expect, test, type Route } from '@playwright/test'
import { mockApi } from './mockApi'

/** SP-297 — outside the allowed networks the app says so and offers to try again, instead of loading for ever. */
test('outside the allowed networks a message is shown until the network is right', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const refuse = (r: Route) =>
    r.fulfill({ status: 403, contentType: 'application/problem+json', json: { status: 403, detail: 'Your organization only allows access from specific networks.', code: 'network_location' } })
  await page.route(/\/api\/v1\/auth\/me$/, refuse)
  await page.goto('/')
  await expect(page.getByText('Your organization only allows access from specific networks.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Sign out' })).toHaveAttribute('href', '/api/v1/auth/signout')
  await page.unroute(/\/api\/v1\/auth\/me$/, refuse)
  await page.getByRole('button', { name: 'Try again' }).click()
  await expect(page.getByText('Your organization only allows access from specific networks.')).toHaveCount(0)
  await expect(page.getByRole('navigation').first()).toBeVisible()
})

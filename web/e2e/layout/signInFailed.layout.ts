import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

/** An account BlueDrive doesn't let in is told why; it used to be sent to sign in again, round and round. */
test('a refused sign-in says why and does not start again by itself', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  let signIns = 0
  await page.route(/\/api\/v1\/auth\/signin/, (r) => {
    signIns++
    return r.fulfill({ body: '' })
  })
  await page.goto('/login?error=not_licensed&returnUrl=%2Fshared')
  await expect(page.getByText("Your account doesn't have a BlueDrive license")).toBeVisible()
  await expect(page.getByRole('status').filter({ hasText: 'still no license' })).toContainText(/\d:\d\d/)
  await expect(page.getByRole('link', { name: 'Check again' })).toHaveAttribute('href', '/api/v1/auth/signin?returnUrl=%2Fshared')
  await expect(page.getByRole('link', { name: 'Use another account' })).toHaveAttribute('href', '/api/v1/auth/signin?returnUrl=%2Fshared&otherAccount=true')
  await page.waitForTimeout(500)
  expect(new URL(page.url()).pathname).toBe('/login')
  expect(signIns).toBe(0)

  // Anything else in the address is not shown.
  await page.goto('/login?error=Call%20this%20number')
  await expect(page.getByText("You couldn't be signed in")).toBeVisible()
  await expect(page.getByText('Call this number')).toHaveCount(0)
})

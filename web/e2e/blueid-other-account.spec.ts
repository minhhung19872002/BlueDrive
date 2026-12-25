import { expect, test } from '@playwright/test'
import { atBlueId, MEMBERS, PASSWORD, signIn } from './blueid'

/**
 * The page for someone BlueDrive does not let in: "Use another account" opens BlueID's account picker within the same sign-in, and the
 * other person lands on the page that was asked for (it used to sign out and leave them at BlueID's portal).
 */
test('another account chosen after a refused sign-in comes back to BlueDrive', async ({ browser }) => {
  test.setTimeout(120_000)
  const first = await signIn(browser, MEMBERS[0])
  try {
    const page = first.page
    await page.goto('/login?error=not_licensed&returnUrl=%2Fshared')
    await page.getByRole('link', { name: 'Dùng tài khoản khác' }).click()
    await page.waitForURL((url) => atBlueId(url) && url.pathname.startsWith('/accounts'))
    await page.locator('a[href*="/login"], button').filter({ hasText: /another|khác/i }).first().click()
    await page.waitForURL((url) => atBlueId(url) && url.pathname.startsWith('/login'))
    await page.fill('input[name=UserName]', MEMBERS[1])
    await page.getByRole('button', { name: /next|tiếp/i }).click()
    await page.locator('input[type=password]').fill(PASSWORD)
    await page.locator('button[type=submit]').first().click()
    await page.waitForURL((url) => !atBlueId(url) && url.pathname === '/shared', { timeout: 30_000 })
    const me = await (await page.request.get('/api/v1/auth/me')).json()
    expect(me.id).not.toBe(first.id)
    expect(me.email).toBe(MEMBERS[1])
  } finally {
    await first.api.dispose()
    await first.context.close()
  }
})

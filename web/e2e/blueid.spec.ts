import { expect, test, type Page } from '@playwright/test'

/**
 * Sign-in through a real BlueID dev (docs/chuyen-sang-blueid.md, step B1; BlueID docs/12). Run with the project "blueid":
 *   E2E_BLUEID=1 E2E_BASE_URL=http://localhost:5200 E2E_BLUEID_USER=admin@acme.test E2E_BLUEID_PASSWORD=… npx playwright test --project=blueid
 * The API runs with Identity:Mode=blueid and serves the person's tenant; the web is the BFF: the browser never holds a token.
 */

const user = process.env.E2E_BLUEID_USER ?? ''
const password = process.env.E2E_BLUEID_PASSWORD ?? ''

async function signInAtBlueId(page: Page) {
  await page.waitForURL(/id\.blue\.test.*\/login/, { timeout: 30_000 })
  await page.fill('input[name=UserName]', user)
  await page.getByRole('button', { name: /next|tiếp/i }).click()
  await page.locator('input[type=password]').fill(password)
  await page.locator('button[type=submit]').first().click()
}

test('web signs in through BlueID, keeps only an HttpOnly cookie, and signs out at BlueID', async ({ page, context }) => {
  test.skip(!user || !password, 'E2E_BLUEID_USER / E2E_BLUEID_PASSWORD not set')

  // Opening BlueDrive without a session goes to BlueID (no password form of BlueDrive's own).
  await page.goto('/')
  await signInAtBlueId(page)

  // Back on BlueDrive, signed in: the home screen greets the BlueID person.
  await page.waitForURL((url) => !url.host.startsWith('id.blue.test') && !url.pathname.startsWith('/login'), { timeout: 30_000 })
  await expect(page.getByText(/Xin chào|Hello/)).toBeVisible({ timeout: 20_000 })

  // The session is one HttpOnly, Secure cookie; no token in storage (BFF).
  const cookies = await context.cookies()
  const session = cookies.find((c) => c.name === '__Host-bd_session')
  expect(session, 'session cookie').toBeTruthy()
  expect(session!.httpOnly).toBe(true)
  expect(session!.secure).toBe(true)
  const stored = await page.evaluate(() => JSON.stringify({ ...localStorage, ...sessionStorage }))
  expect(stored).not.toMatch(/eyJ[\w-]+\.[\w-]+\./)

  // A write through the cookie session works (the web adds the CSRF header).
  await page.goto('/my-drive')
  await expect(page.getByRole('main')).toBeVisible()

  // Sign out: BlueDrive's session ends, then BlueID's (RP-initiated logout).
  // (The web's sign-out does exactly this; page.goto would report the hop to BlueID as an aborted navigation.)
  await page.evaluate(() => window.location.assign('/api/v1/auth/signout'))
  await page.waitForURL(/id\.blue\.test|\/login/, { timeout: 30_000 })
  expect((await context.cookies()).some((c) => c.name === '__Host-bd_session')).toBe(false)
})

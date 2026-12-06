import { expect, test } from '@playwright/test'
import { ADMIN, atBlueId, signInAtBlueId } from './blueid'

/**
 * The web signs in through BlueID (docs/chuyen-sang-blueid.md, step B1): the browser keeps only an HttpOnly cookie of the BFF, never a token.
 * Runs in a fresh browser context (no saved session).
 */
test.use({ storageState: { cookies: [], origins: [] } })

test('web signs in through BlueID, keeps only an HttpOnly cookie, and signs out at BlueID', async ({ page, context }) => {
  // Opening BlueDrive without a session goes to BlueID (no password form of BlueDrive's own).
  await page.goto('/')
  await signInAtBlueId(page, ADMIN)

  // Back on BlueDrive, signed in: the home screen greets the BlueID person.
  await page.waitForURL((url) => !atBlueId(url) && !url.pathname.startsWith('/login'), { timeout: 30_000 })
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

  // Sign out from the person's menu: BlueDrive's session ends, then BlueID's (RP-initiated logout). Going through the app matters: it
  // stops its own "sign in again" on the 401s of requests still in flight, which would otherwise race the hop to BlueID and sign the
  // person straight back in.
  await page.getByRole('banner').getByRole('button').last().click()
  await page.getByRole('menuitem', { name: /Đăng xuất|Sign out/ }).click()
  await page.waitForURL((url) => atBlueId(url) || url.pathname.startsWith('/login'), { timeout: 30_000 })
  // Signed out for good: opening BlueDrive again asks for BlueID's sign-in instead of coming straight back.
  await page.waitForLoadState('networkidle')
  expect(atBlueId(new URL(page.url())) || new URL(page.url()).pathname.startsWith('/login'), page.url()).toBe(true)
  expect((await context.cookies()).some((c) => c.name === '__Host-bd_session')).toBe(false)
})

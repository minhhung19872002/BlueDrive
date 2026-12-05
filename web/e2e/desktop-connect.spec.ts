import { createHash, randomBytes } from 'node:crypto'
import { expect, test } from '@playwright/test'

/**
 * BlueDrive Desktop sign-in (step B4): the desktop app opens /connect/authorize on the server, which sends the browser on to BlueID where the
 * desktop signs in as its own public client (PKCE). Nothing of BlueDrive's own session is used. The device then enrols with its BlueID
 * token and shows in "Thiết bị đã kết nối" (integration tests BlueIdDesktopTests cover enrolment and revocation).
 */
test('BlueDrive Desktop đăng nhập qua BlueID, trang thiết bị mở được', async ({ page }) => {
  const port = 50000 + Math.floor(Math.random() * 9000)
  const redirect = `http://127.0.0.1:${port}/oauth/callback`
  const challenge = createHash('sha256').update(randomBytes(48).toString('base64url')).digest('base64url')
  const authorize = page.waitForRequest((r) => /id\.blue\.test.*\/authorize/.test(r.url()), { timeout: 30_000 })
  await page.goto(
    `/connect/authorize?client_id=bluedrive-desktop&redirect_uri=${encodeURIComponent(redirect)}&code_challenge=${challenge}` +
      '&code_challenge_method=S256&state=e2e',
  )
  const url = new URL((await authorize).url())
  expect(url.searchParams.get('code_challenge')).toBe(challenge)
  expect(url.searchParams.get('code_challenge_method')).toBe('S256')

  await page.goto('/devices')
  await expect(page.getByRole('main')).toBeVisible()
})

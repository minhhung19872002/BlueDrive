import { expect, test } from '@playwright/test'
import { ADMIN, atBlueId, CSRF, PASSWORD } from './blueid'

/**
 * The file picker another Blue product opens in a popup (BlueMail D2): the opener gets `bluedrive.picker.picked` with the chosen files by
 * postMessage, only when its origin is allowed (`Picker:AllowedOrigins`; the E2E API allows the web's own origin), and the popup closes.
 */
test('file picker sends the chosen file to an allowed opener', async ({ page, baseURL }) => {
  test.setTimeout(60_000)
  await page.goto('/')
  const origin = new URL(baseURL!).origin
  const marker = `pick${Date.now().toString(36)}`
  const me = await (await page.request.get('/api/v1/auth/me')).json() as { personalWorkspaceId: string }
  const upload = await page.request.post('/api/v1/files/upload', {
    headers: CSRF,
    multipart: { workspaceId: me.personalWorkspaceId, file: { name: `${marker}.txt`, mimeType: 'text/plain', buffer: Buffer.from('picked') } },
  })
  expect(upload.ok()).toBeTruthy()
  const fileId = (await upload.json() as { fileId: string }).fileId

  // An origin that is not allowed: the picker refuses and sends nothing.
  const refused = await page.context().newPage()
  await refused.goto('/picker?origin=https://evil.example')
  await expect(refused.getByText(/chỉ mở được từ một ứng dụng blue|only be opened from an allowed blue/i)).toBeVisible()
  await refused.close()

  await page.evaluate(() => {
    const w = window as unknown as { picked: unknown[] }
    w.picked = []
    window.addEventListener('message', (e) => { if (e.data?.type?.startsWith('bluedrive.picker.')) w.picked.push(e.data) })
  })
  const popupPromise = page.waitForEvent('popup')
  await page.evaluate((o) => { window.open(`/picker?origin=${encodeURIComponent(o)}`, 'picker', 'width=640,height=640') }, origin)
  const popup = await popupPromise
  await popup.getByRole('tab', { name: /gần đây|recent/i }).click()
  await popup.getByRole('checkbox', { name: new RegExp(marker) }).check()
  const closed = popup.waitForEvent('close')
  await popup.getByRole('button', { name: /^(chọn|select)$/i }).click()
  await closed

  const picked = await page.evaluate(() => (window as unknown as { picked: { type: string, files?: { id: string, name: string, webUrl: string }[] }[] }).picked)
  expect(picked[0].type).toBe('bluedrive.picker.picked')
  expect(picked[0].files).toHaveLength(1)
  expect(picked[0].files![0]).toMatchObject({ id: fileId, name: `${marker}.txt` })
  expect(picked[0].files![0].webUrl).toBe(`${origin}/files/${fileId}`)
})

/**
 * Not signed in to BlueDrive: the picker must not go to BlueID itself (BlueID's Cross-Origin-Opener-Policy would cut it from its opener).
 * It offers a sign-in in a window of its own, which ends on /auth/done and closes; the picker then lists the files and still reaches the
 * opener.
 */
test('file picker signs in through a window of its own and keeps its opener', async ({ page, browser, baseURL }) => {
  test.setTimeout(120_000)
  // A file to pick, uploaded with the saved session.
  await page.goto('/')
  const marker = `signin${Date.now().toString(36)}`
  const me = await (await page.request.get('/api/v1/auth/me')).json() as { personalWorkspaceId: string }
  const upload = await page.request.post('/api/v1/files/upload', {
    headers: CSRF,
    multipart: { workspaceId: me.personalWorkspaceId, file: { name: `${marker}.txt`, mimeType: 'text/plain', buffer: Buffer.from('picked') } },
  })
  expect(upload.ok()).toBeTruthy()
  const fileId = (await upload.json() as { fileId: string }).fileId

  // The opener, in a browser without any BlueDrive session.
  const origin = new URL(baseURL!).origin
  const context = await browser.newContext({ storageState: { cookies: [], origins: [] }, ignoreHTTPSErrors: true })
  try {
    const opener = await context.newPage()
    await opener.goto('/auth/done')
    await opener.evaluate(() => {
      const w = window as unknown as { picked: unknown[] }
      w.picked = []
      window.addEventListener('message', (e) => { if (e.data?.type?.startsWith('bluedrive.picker.')) w.picked.push(e.data) })
    })
    const pickerPromise = opener.waitForEvent('popup')
    await opener.evaluate((o) => { window.open(`/picker?origin=${encodeURIComponent(o)}`, 'picker', 'width=640,height=640') }, origin)
    const picker = await pickerPromise

    await expect(picker.getByText(/đăng nhập bluedrive|sign in to bluedrive/i)).toBeVisible()
    expect(atBlueId(new URL(picker.url())), 'the picker stays on BlueDrive').toBe(false)
    const signInPromise = picker.waitForEvent('popup')
    await picker.getByRole('button', { name: /^(đăng nhập|sign in)$/i }).click()
    const signIn = await signInPromise
    await signIn.waitForURL((url) => atBlueId(url) && url.pathname.startsWith('/login'), { timeout: 30_000 })
    await signIn.fill('input[name=UserName]', ADMIN)
    await signIn.getByRole('button', { name: /next|tiếp/i }).click()
    await signIn.locator('input[type=password]').fill(PASSWORD)
    const signInClosed = signIn.waitForEvent('close', { timeout: 30_000 })
    await signIn.locator('button[type=submit]').first().click()
    await signInClosed

    await picker.getByRole('tab', { name: /gần đây|recent/i }).click()
    await picker.getByRole('checkbox', { name: new RegExp(marker) }).check()
    const closed = picker.waitForEvent('close')
    await picker.getByRole('button', { name: /^(chọn|select)$/i }).click()
    await closed

    const picked = await opener.evaluate(() => (window as unknown as { picked: { type: string, files?: { id: string }[] }[] }).picked)
    expect(picked[0]?.type).toBe('bluedrive.picker.picked')
    expect(picked[0].files![0].id).toBe(fileId)
  } finally {
    await context.close()
  }
})


import { expect, test } from '@playwright/test'
import { CSRF } from './blueid'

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

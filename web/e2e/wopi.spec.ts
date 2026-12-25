import { expect, test, type FrameLocator, type Page } from '@playwright/test'
import { CSRF } from './blueid'

/**
 * BlueOffice through WOPI, end to end with a running BlueOffice dev (discovery http://localhost:5310/hosting/discovery, its bluedrive host
 * pointed at the API on 5132 — docs/chuyen-sang-blueid.md "Thử chung"); that test is skipped unless E2E_BLUEOFFICE=1 (CI has no BlueOffice).
 * The PostMessage test needs no BlueOffice: the launch and the editor page are stand-ins served by page.route.
 * The document signals (page rendered, word count, view banner) are BlueOffice's own test ids.
 */

const stamp = Date.now().toString(36)

async function newDocument(page: Page) {
  await page.goto('/')
  const headers = { ...CSRF, 'Content-Type': 'application/json' }
  const me = await (await page.request.get('/api/v1/auth/me')).json()
  const created = await page.request.post('/api/v1/office/new', {
    headers, data: { workspaceId: me.personalWorkspaceId, folderId: null, kind: 'docx', name: `WOPI e2e ${stamp}` },
  })
  expect(created.ok(), await created.text()).toBeTruthy()
  const id = ((await created.json()) as { fileId: string }).fileId
  return { id, headers }
}

async function versions(page: Page, id: string): Promise<number> {
  const res = await page.request.get(`/api/v1/files/${id}/versions`)
  expect(res.ok()).toBeTruthy()
  const body = await res.json()
  return (Array.isArray(body) ? body : body.items).length
}

/** The BlueOffice editor inside the host page's iframe, with page 1 of the document drawn. */
async function editor(page: Page): Promise<FrameLocator> {
  const f = page.frameLocator('iframe[name="blueoffice-frame"]')
  await expect(f.locator('.bo-page[data-page="1"]')).toHaveAttribute('data-rendered', 'true', { timeout: 60_000 })
  await expect(f.getByTestId('status-words')).toBeVisible()
  return f
}

test('a Word document opens in BlueOffice to read, then to edit, and the save comes back as a new version', async ({ page }) => {
  test.setTimeout(180_000)
  test.skip(!process.env.E2E_BLUEOFFICE, 'needs BlueOffice dev (E2E_BLUEOFFICE=1)')
  const { id, headers } = await newDocument(page)
  try {
    // The file page offers BlueOffice for .docx.
    await page.goto(`/files/${id}`)
    await expect(page.getByRole('button', { name: /Mở bằng BlueOffice|Open in BlueOffice/ })).toBeVisible({ timeout: 20_000 })

    // Read only: the view banner, and typing changes nothing.
    await page.goto(`/files/${id}/office?action=view`)
    const viewer = await editor(page)
    await expect(viewer.getByTestId('hosted-banner')).toHaveAttribute('data-mode', 'view')
    const before = await viewer.getByTestId('status-words').innerText()
    await viewer.locator('.bo-page[data-page="1"]').click()
    await page.keyboard.insertText('E2E ')
    await page.waitForTimeout(500)
    await expect(viewer.getByTestId('status-words')).toHaveText(before)
    // BlueOffice's own Close button reaches the host page (UI_Close), which goes back to the file.
    await viewer.getByTestId('hosted-close').click()
    await expect(page).toHaveURL(new RegExp(`/files/${id}$`))

    // Edit: no view banner; one word typed, Ctrl+S, and BlueOffice's PutFile makes a new version on BlueDrive.
    // Opened from the file page's button, as a person does: closing then comes back to the file.
    const versionsBefore = await versions(page, id)
    await page.goto(`/files/${id}`)
    await page.getByRole('button', { name: /Mở bằng BlueOffice|Open in BlueOffice/ }).click()
    await expect(page).toHaveURL(new RegExp(`/files/${id}/office$`))
    const edit = await editor(page)
    await expect(edit.getByTestId('hosted-banner')).toHaveCount(0)
    const words = Number((await edit.getByTestId('status-words').innerText()).replace(/\D+/g, '') || 0)
    await edit.locator('.bo-page[data-page="1"]').click()
    await page.keyboard.press('Control+Home')
    await page.keyboard.insertText('E2E ')
    await expect.poll(async () => Number((await edit.getByTestId('status-words').innerText()).replace(/\D+/g, '') || 0)).toBe(words + 1)
    await page.keyboard.press('Control+s')
    await expect.poll(() => versions(page, id), { timeout: 60_000, message: 'PutFile made a new version' }).toBeGreaterThan(versionsBefore)

    // Closing goes back to the file.
    await page.getByRole('button', { name: /Đóng|Close/ }).first().click()
    await expect(page).toHaveURL(new RegExp(`/files/${id}$`))
  } finally {
    const items = [{ type: 'file', id }]
    await page.request.post('/api/v1/items/delete', { headers, data: { items } })
    for (let i = 0; i < 2; i++) await page.request.post('/api/v1/trash/purge', { headers, data: items })
  }
})

/** A stand-in editor page: notes Host_PostmessageReady — listening only some time after its load, as BlueOffice does — and lets the test post messages to the host page. */
const FAKE_EDITOR = 'http://blueoffice.test'
const fakeEditorHtml = `<!doctype html><html><body><p>Fake editor</p><script>
setTimeout(() => window.addEventListener('message', (e) => {
  try { if (JSON.parse(e.data).MessageId === 'Host_PostmessageReady') document.body.dataset.ready = e.origin } catch {}
}), 1500)
</script></body></html>`

test('the host page answers the editor WOPI messages: share, close; other origins are ignored', async ({ page }) => {
  const { id, headers } = await newDocument(page)
  try {
    await page.route(`**/api/v1/files/${id}/office**`, (route) => route.fulfill({
      json: { app: 'BlueOffice', action: 'edit', actionUrl: `${FAKE_EDITOR}/edit?WOPISrc=x`, accessToken: 'stand-in', accessTokenTtl: Date.now() + 3_600_000 },
    }))
    await page.route(`${FAKE_EDITOR}/**`, (route) => route.fulfill({ contentType: 'text/html', body: fakeEditorHtml }))
    await page.goto(`/files/${id}`)
    await page.goto(`/files/${id}/office`)
    const frame = page.frameLocator('iframe[name="blueoffice-frame"]')
    // Host_PostmessageReady reached the editor, from the web's own origin.
    await expect(frame.locator('body')).toHaveAttribute('data-ready', new URL(page.url()).origin)
    const post = (messageId: string) => frame.locator('body').evaluate((_, m) =>
      window.parent.postMessage(JSON.stringify({ MessageId: m, SendTime: Date.now(), Values: {} }), '*'), messageId)

    // UI_Sharing opens BlueDrive's share dialog.
    await post('UI_Sharing')
    const share = page.getByRole('dialog').filter({ hasText: /Chia sẻ|Share/ })
    await expect(share).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(share).toBeHidden()

    // The same message from the host page itself (not the editor's frame and origin) does nothing.
    await page.evaluate(() => window.postMessage(JSON.stringify({ MessageId: 'UI_Close' }), '*'))
    await page.waitForTimeout(300)
    await expect(page).toHaveURL(new RegExp(`/files/${id}/office$`))

    // The greeting stopped with the editor's first message.
    await frame.locator('body').evaluate((b) => { delete b.dataset.ready })
    await page.waitForTimeout(1_500)
    await expect(frame.locator('body')).not.toHaveAttribute('data-ready')

    // UI_Close from the editor goes back to the file.
    await post('UI_Close')
    await expect(page).toHaveURL(new RegExp(`/files/${id}$`))
  } finally {
    const items = [{ type: 'file', id }]
    await page.request.post('/api/v1/items/delete', { headers, data: { items } })
    for (let i = 0; i < 2; i++) await page.request.post('/api/v1/trash/purge', { headers, data: items })
  }
})

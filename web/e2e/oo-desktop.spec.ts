import { expect, test, type Page } from '@playwright/test'
import { CSRF } from './blueid'

/**
 * ONLYOFFICE Desktop Editors provider "bluedrive" (Sync-Phase 8b). The desktop app is simulated by window.AscDesktopEditor, which records
 * the execCommand calls the pages make (portal:login, open:document…).
 */
async function fakeDesktopEditors(page: Page) {
  await page.addInitScript(() => {
    const calls: { command: string; params: unknown }[] = []
    ;(window as unknown as { __oo: typeof calls }).__oo = calls
    ;(window as unknown as { AscDesktopEditor: unknown }).AscDesktopEditor = {
      execCommand: (command: string, params: string) => calls.push({ command, params: params ? JSON.parse(params) : null }),
    }
  })
}

const calls = (page: Page) => page.evaluate(() => (window as unknown as { __oo: { command: string; params: Record<string, string> }[] }).__oo)

test('ONLYOFFICE Desktop Editors: BlueDrive Desktop mở tài liệu trên trang soạn thảo web', async ({ page }) => {
  // The calls BlueDrive Desktop makes with its BlueID token; here the administrator's session (cookie + CSRF header).
  await page.goto('/')
  const request = page.request
  const auth = CSRF
  const me = await (await request.get('/api/v1/auth/me', { headers: auth })).json()
  const upload = await request.post('/api/v1/files/upload', {
    headers: auth,
    multipart: {
      file: { name: `Cùng soạn ${Date.now()}.docx`, mimeType: 'application/octet-stream', buffer: Buffer.from('PK') },
      workspaceId: me.personalWorkspaceId,
    },
  })
  // A minimal .docx may be refused by the content check: fall back to any existing Word file of the user.
  let fileId: string
  if (upload.ok()) fileId = (await upload.json()).fileId
  else {
    const items = await (await request.get(`/api/v1/workspaces/${me.personalWorkspaceId}/items?pageSize=200`, { headers: auth })).json()
    const docx = items.items.find((i: { extension: string }) => i.extension === 'docx')
    test.skip(!docx, 'Không có tệp Word để thử')
    fileId = docx.id
  }

  // The uploaded file is a 2-byte stub, not a real Word document: remove it afterwards so it does not
  // linger in the admin's drive (opening it in ONLYOFFICE shows the TXT encoding dialog).
  try {
    // "Cùng soạn thảo bằng ONLYOFFICE": the desktop app gets the address of the web editor…
    const link = await (await request.post('/api/v1/onlyoffice-desktop/tickets', { headers: auth, data: { fileId } })).json()
    const openPath = new URL(link.url, 'http://x').pathname + new URL(link.url, 'http://x').search

    // …which ONLYOFFICE Desktop Editors opens; the person is signed in through BlueID like on the web (here: already signed in).
    await fakeDesktopEditors(page)
    await page.goto(openPath)
    await expect(page).toHaveURL(new RegExp(`/files/${fileId}/edit`), { timeout: 15_000 })
    const login = (await calls(page)).find((c) => c.command === 'portal:login')
    expect(login?.params.provider).toBe('bluedrive')
    expect(login?.params.userId).toBe(me.id)
    expect(await page.evaluate(() => document.documentElement.classList.contains('bd-oo-desktop'))).toBe(true)
  } finally {
    if (upload.ok()) {
      await request.post('/api/v1/items/delete', { headers: auth, data: { items: [{ type: 'file', id: fileId }] } })
      // Out of the trash, then out of the second stage (spec 8.1).
      for (let i = 0; i < 2; i++) await request.post('/api/v1/trash/purge', { headers: auth, data: [{ type: 'file', id: fileId }] })
    }
  }
})

test('ONLYOFFICE Desktop Editors: trang kết nối đăng ký BlueDrive vào "Đám mây đã kết nối"', async ({ page }) => {
  await fakeDesktopEditors(page)
  await page.goto('/oo-desktop')
  await expect(page).toHaveURL(/\/my-drive/)
  expect((await calls(page)).map((c) => c.command)).toContain('portal:login')
  await expect(page.locator('.bd-header')).toBeHidden()
})

import { expect, test, type APIRequestContext, type Browser, type Page } from '@playwright/test'
import { adminApi, MEMBERS, pageOf, releaseTestUser, testUser, type TestUser } from './blueid'
import { openContextMenu } from './helpers'

/**
 * Two users share documents with each other through the UI (#19, #45, #49, #72):
 * A shares with B (edit) → B sees it in "Được chia sẻ", opens and renames it, gets a notification;
 * B shares back with A (view only) → A cannot rename it; A revokes → B loses access.
 * People are BlueID's (acme.test); their files are created through the API and removed afterwards, their roles restored.
 */
const stamp = Date.now().toString().slice(-6)
let adminRequest: APIRequestContext
const users: TestUser[] = []

async function upload(u: TestUser, name: string, text: string): Promise<string> {
  const r = await u.person.api.post('/api/v1/files/upload', {
    multipart: { file: { name, mimeType: 'text/plain', buffer: Buffer.from(text) }, workspaceId: u.ws },
  })
  expect(r.ok(), await r.text()).toBeTruthy()
  return (await r.json()).fileId
}

/** The person's own browser page, already signed in at BlueID. */
async function loginPage(_browser: Browser, u: TestUser): Promise<Page> {
  return pageOf(u)
}

async function contextMenu(page: Page, name: string) {
  await openContextMenu(page, page.getByRole('row', { name: new RegExp(name) }).getByText(name))
}

async function shareWith(page: Page, fileName: string, user: TestUser, level: RegExp) {
  await contextMenu(page, fileName)
  await page.getByRole('menuitem', { name: /Chia sẻ$/ }).click()
  const dlg = page.getByRole('dialog')
  await dlg.locator('.ant-select').first().click()
  await page.keyboard.type(user.fullName)
  await page.locator('.ant-select-dropdown:visible').getByText(user.fullName).first().click()
  await page.keyboard.press('Escape')
  await dlg.getByRole('combobox', { name: 'Cấp quyền' }).first().click({ force: true })
  await page.locator('.ant-select-dropdown:visible').getByTitle(level).or(page.locator('.ant-select-dropdown:visible').getByText(level)).first().click()
  await dlg.getByRole('textbox', { name: /Lời nhắn/ }).fill(`Gửi ${user.fullName} (E2E)`)
  await Promise.all([
    page.waitForResponse((r) => r.url().endsWith('/permissions') && r.request().method() === 'POST' && r.ok()),
    dlg.getByRole('button', { name: /Chia sẻ$/ }).last().click(),
  ])
  await expect(dlg.getByText(user.fullName).last()).toBeVisible()
  await dlg.getByRole('button', { name: /Close|Đóng/ }).first().click()
}

test.beforeAll(async ({ baseURL, browser }) => {
  test.setTimeout(120_000)
  adminRequest = await adminApi(baseURL)
  users.push(await testUser(browser, adminRequest, MEMBERS[0], 'bien_tap'))
  users.push(await testUser(browser, adminRequest, MEMBERS[1], 'bien_tap'))
})

test.afterAll(async () => {
  for (const u of users) await releaseTestUser(adminRequest, u, stamp)
  await adminRequest.dispose()
})

test('hai người dùng chia sẻ tài liệu qua lại', async ({ browser }) => {
  test.setTimeout(180_000)
  const [a, b] = users
  const fileA = `bao-cao-cua-A-${stamp}.txt`
  const fileB = `ke-hoach-cua-B-${stamp}.txt`
  const fileAId = await upload(a, fileA, 'Báo cáo của người gửi')
  const fileBId = await upload(b, fileB, 'Kế hoạch của người nhận')

  // A → B with edit rights.
  const pageA = await loginPage(browser, a)
  await pageA.goto('/my-drive')
  await shareWith(pageA, fileA, b, /^Chỉnh sửa$/)

  // B: notification + "Được chia sẻ" + open + rename (edit right).
  const pageB = await loginPage(browser, b)
  const notes = await (await b.person.api.get('/api/v1/notifications?page=1&pageSize=20')).json()
  expect(JSON.stringify(notes.items)).toContain(fileA)
  await pageB.goto('/shared')
  const rowB = pageB.getByRole('row', { name: new RegExp(fileA) })
  await expect(rowB).toBeVisible({ timeout: 15_000 })
  await expect(rowB).toContainText(a.fullName)
  await rowB.getByText(fileA).click()
  await expect(pageB.getByText('Báo cáo của người gửi')).toBeVisible({ timeout: 15_000 })
  await pageB.getByRole('button', { name: 'Đóng' }).first().click()
  const renamed = `bao-cao-B-da-sua-${stamp}.txt`
  await contextMenu(pageB, fileA)
  await pageB.getByRole('menuitem', { name: /^Đổi tên/ }).click()
  const box = pageB.getByRole('dialog').getByRole('textbox')
  await box.press('Control+A')
  await box.pressSequentially(renamed)
  await pageB.getByRole('dialog').getByRole('button', { name: /Lưu|Đồng ý|OK|Đổi tên/ }).click()
  await expect(pageB.getByRole('row', { name: new RegExp(renamed) })).toBeVisible()
  // A sees the rename in their own drive.
  await pageA.goto('/my-drive')
  await expect(pageA.getByRole('row', { name: new RegExp(renamed) })).toBeVisible()

  // B → A view only.
  await pageB.goto('/my-drive')
  await shareWith(pageB, fileB, a, /^Chỉ xem$/)
  await pageA.goto('/shared')
  const rowA = pageA.getByRole('row', { name: new RegExp(fileB) })
  await expect(rowA).toBeVisible({ timeout: 15_000 })
  await rowA.getByText(fileB).click()
  await expect(pageA.getByText('Kế hoạch của người nhận')).toBeVisible({ timeout: 15_000 })
  await pageA.getByRole('button', { name: 'Đóng' }).first().click()
  await contextMenu(pageA, fileB)
  await expect(pageA.getByRole('menuitem', { name: /^Đổi tên/ })).toHaveCount(0)
  await expect(pageA.getByRole('menuitem', { name: /^Xóa/ })).toHaveCount(0)
  await pageA.keyboard.press('Escape')
  // The API refuses an edit too.
  const forbidden = await a.person.api.put(`/api/v1/files/${fileBId}/name`, {
    data: { name: 'khong-duoc-doi.txt' },
  })
  expect(forbidden.status()).toBeGreaterThanOrEqual(403)

  // Folder shares are inherited: B browses A's shared folder down to a file in a sub-folder.
  const folderName = `Thu-muc-chung-${stamp}`
  const top = (await (await a.person.api.post('/api/v1/folders', { data: { workspaceId: a.ws, name: folderName } })).json()).id
  const sub = (await (await a.person.api.post('/api/v1/folders', { data: { workspaceId: a.ws, parentId: top, name: 'Thư mục con' } })).json()).id
  const deep = await a.person.api.post('/api/v1/files/upload', {
    multipart: { file: { name: `sau-${stamp}.txt`, mimeType: 'text/plain', buffer: Buffer.from('Tệp trong thư mục con') }, workspaceId: a.ws, folderId: sub },
  })
  expect(deep.ok()).toBeTruthy()
  await pageA.goto('/my-drive')
  await shareWith(pageA, folderName, b, /^Chỉ xem$/)
  await pageB.goto('/shared')
  await pageB.getByRole('row', { name: new RegExp(folderName) }).getByText(folderName).click()
  await expect(pageB).toHaveURL(new RegExp(`folder=${top}`))
  await pageB.getByRole('row', { name: /Thư mục con/ }).getByText('Thư mục con').click()
  await expect(pageB).toHaveURL(new RegExp(`folder=${sub}`))
  await pageB.getByRole('row', { name: new RegExp(`sau-${stamp}`) }).getByText(`sau-${stamp}.txt`).click()
  await expect(pageB.getByText('Tệp trong thư mục con')).toBeVisible({ timeout: 15_000 })
  await pageB.getByRole('button', { name: 'Đóng' }).first().click()
  // The sub-folder's share dialog lists the inherited access with where it comes from; it cannot be removed there
  // (stop inheriting first).
  await pageA.goto(`/my-drive?folder=${top}`)
  await contextMenu(pageA, 'Thư mục con')
  await pageA.getByRole('menuitem', { name: /Chia sẻ$/ }).click()
  const inheritedRow = pageA.getByRole('dialog').getByRole('listitem').filter({ hasText: b.fullName })
  await expect(inheritedRow).toBeVisible()
  await expect(inheritedRow.getByRole('button', { name: 'Gỡ quyền' })).toHaveCount(0)
  await pageA.getByRole('dialog').getByRole('button', { name: /Close|Đóng/ }).first().click()

  // A revokes the share → B no longer sees nor opens the file.
  const access: { entries: { id: string; principalId: string; editable: boolean }[] } = await (
    await a.person.api.get(`/api/v1/items/${fileAId}/permissions`)
  ).json()
  const granted = access.entries.filter((e) => e.principalId === b.id && e.editable)
  expect(granted.length).toBeGreaterThan(0)
  for (const e of granted) expect((await a.person.api.delete(`/api/v1/items/${fileAId}/permissions/${e.id}`)).ok()).toBeTruthy()
  await pageB.goto('/shared')
  await pageB.waitForLoadState('networkidle')
  await expect(pageB.getByRole('row', { name: new RegExp(renamed) })).toHaveCount(0)
  expect((await b.person.api.get(`/api/v1/files/${fileAId}`)).status()).toBe(404)

  // Spec 5.2: B opens the address → "Bạn cần quyền truy cập" → asks; A approves on "Yêu cầu quyền truy cập" → B opens it again.
  await pageB.goto(`/files/${fileAId}`)
  await expect(pageB.getByText('Bạn cần quyền truy cập')).toBeVisible({ timeout: 15_000 })
  await pageB.getByRole('textbox', { name: 'Lời nhắn' }).fill('Cho mình xem lại báo cáo (E2E)')
  await pageB.getByRole('button', { name: 'Gửi yêu cầu' }).click()
  await expect(pageB.getByText(/đang chờ duyệt/)).toBeVisible()
  await pageA.goto('/access-requests')
  const request = pageA.getByRole('row', { name: new RegExp(b.fullName) })
  await expect(request).toContainText(renamed)
  await request.getByRole('button', { name: 'Duyệt' }).click()
  await Promise.all([
    pageA.waitForResponse((r) => r.url().includes('/decide') && r.ok()),
    pageA.getByRole('dialog').getByRole('button', { name: 'Duyệt' }).click(),
  ])
  expect((await b.person.api.get(`/api/v1/files/${fileAId}`)).ok()).toBeTruthy()

  await pageA.close()
  await pageB.close()
})

test('đổi hoặc gỡ quyền trong hộp thoại chỉ lưu khi bấm "Lưu"', async ({ browser }) => {
  const [a, b] = users
  const name = `luu-sau-${stamp}.txt`
  const fileId = await upload(a, name, 'Đổi quyền rồi mới lưu')
  const levels: { id: string; code: string }[] = await (await a.person.api.get('/api/v1/permission-levels')).json()
  const level = (code: string) => levels.find((l) => l.code === code)!.id
  const granted = await a.person.api.post(`/api/v1/items/${fileId}/permissions`, {
    data: { targets: [{ kind: 'user', id: b.id }], levelId: level('viewer'), notify: false },
  })
  expect(granted.ok(), await granted.text()).toBeTruthy()
  const levelOfB = async () =>
    ((await (await a.person.api.get(`/api/v1/items/${fileId}/permissions`)).json()).entries as { principalId: string; levelId: string }[])
      .find((e) => e.principalId === b.id)?.levelId

  const page = await loginPage(browser, a)
  await page.goto('/my-drive')
  const writes: string[] = []
  page.on('request', (r) => {
    if (r.url().includes(`/items/${fileId}/permissions/`) && ['PATCH', 'DELETE'].includes(r.method())) writes.push(r.method())
  })
  await contextMenu(page, name)
  await page.getByRole('menuitem', { name: /Chia sẻ$/ }).click()
  const dlg = page.getByRole('dialog')
  const row = dlg.getByRole('listitem').filter({ hasText: b.fullName })
  await row.locator('.ant-select').first().click()
  const options = page.locator('.ant-select-dropdown:visible')
  await options.getByTitle(/^Chỉnh sửa$/).or(options.getByText(/^Chỉnh sửa$/)).first().click()

  // Picked, not saved: nothing sent, the server still says "Người xem", the dialog says there is something to save.
  await expect(dlg.getByText(/thay đổi quyền chưa lưu/)).toBeVisible()
  expect(writes).toEqual([])
  expect(await levelOfB()).toBe(level('viewer'))

  await Promise.all([
    page.waitForResponse((r) => r.url().includes(`/items/${fileId}/permissions/`) && r.request().method() === 'PATCH' && r.ok()),
    dlg.getByRole('button', { name: 'Lưu thay đổi' }).click(),
  ])
  await expect(dlg.getByText(/thay đổi quyền chưa lưu/)).toHaveCount(0)
  expect(await levelOfB()).toBe(level('editor'))

  // Removing is a pending change too: closing without saving asks, and dropping it keeps the access.
  await row.getByRole('button', { name: 'Gỡ quyền' }).click()
  await expect(row.getByText('Sẽ gỡ khi lưu')).toBeVisible()
  await dlg.getByRole('button', { name: /Close|Đóng/ }).first().click()
  await page.getByRole('button', { name: 'Bỏ thay đổi và đóng' }).click()
  expect(writes).toEqual(['PATCH'])
  expect(await levelOfB()).toBe(level('editor'))
})

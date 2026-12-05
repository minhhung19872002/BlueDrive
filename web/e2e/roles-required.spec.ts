import { expect, test, type APIRequestContext } from '@playwright/test'
import { adminApi, MEMBERS, roleIdsOf, setRoleIds, setRoles, signIn, type Person } from './blueid'

/**
 * A person without a role that sees documents signs in but sees none, even in their groups: the group's member list warns about such
 * members. People are BlueID's (acme.test); BlueDrive decides only their roles, which this file restores afterwards.
 */
const stamp = Date.now().toString().slice(-6)
let api: APIRequestContext
let roleId = ''
let spaceId = ''
const restore: { id: string; ids: string[] }[] = []

test.beforeAll(async ({ baseURL }) => {
  api = await adminApi(baseURL)
  // A role granting nothing: the person has a role, but it cannot see documents.
  roleId = (await (await api.post('/api/v1/roles', { data: { code: `e2e_rong_${stamp}`, name: `E2E vai trò trống ${stamp}` } })).json()).id
  const space = await api.post('/api/v1/workspaces', { data: { name: `E2E Nhóm ${stamp}`, type: 'group' } })
  expect(space.ok(), await space.text()).toBeTruthy()
  spaceId = (await space.json()).id
})

test.afterAll(async () => {
  for (const r of restore) await setRoleIds(api, r.id, r.ids)
  if (spaceId) {
    await api.put(`/api/v1/workspaces/${spaceId}/status`, { data: { status: 'deleted' } })
    await api.delete(`/api/v1/workspaces/trash/${spaceId}`)
  }
  if (roleId) await api.delete(`/api/v1/roles/${roleId}`)
  await api.dispose()
})

async function withRoles(person: Person, codes: string[]) {
  restore.push({ id: person.id, ids: await roleIdsOf(api, person.id) })
  await setRoles(api, person.id, codes)
}

test('người dùng là của BlueID: màn hình chỉ gán vai trò, không thêm/xoá', async ({ page }) => {
  await page.goto('/admin/users')
  await expect(page.getByText(/BlueID/).first()).toBeVisible()
  await expect(page.getByRole('main').getByRole('button', { name: /^Thêm/ })).toHaveCount(0)
})

test('thêm vào nhóm người không xem được tài liệu thì cảnh báo', async ({ page, browser }) => {
  const blind = await signIn(browser, MEMBERS[2])
  await blind.context.close()
  await withRoles(blind, [`e2e_rong_${stamp}`])

  await page.goto(`/workspaces/${spaceId}`)
  await page.getByRole('button', { name: /Thành viên/ }).first().click()
  const drawer = page.locator('.ant-drawer-content')
  await drawer.locator('.ant-select').first().click()
  // By e-mail: a partner from the synchronised directory may carry the same name.
  await page.keyboard.type(MEMBERS[2])
  await page.locator('.ant-select-dropdown:visible').getByText(MEMBERS[2]).first().click()
  await page.keyboard.press('Escape')
  await drawer.getByRole('button', { name: /Thêm/ }).click()
  await expect(page.locator('.ant-modal-confirm-title').filter({ hasText: 'Thành viên chưa xem được tư liệu' })).toBeVisible()
  await page.getByRole('button', { name: /OK|Đồng ý|Đã hiểu/ }).last().click()
  // The member list keeps flagging them.
  const row = drawer.getByRole('row').filter({ hasText: MEMBERS[2] })
  await expect(row.getByText('Chưa có vai trò')).toBeVisible()
  await expect(drawer.getByText(/1 thành viên chưa có vai trò được xem tài liệu/)).toBeVisible()
})

test('tài khoản Chỉ xem toàn quyền trong Tài liệu của tôi (như Google Drive)', async ({ browser }) => {
  const viewer = await signIn(browser, MEMBERS[1])
  await withRoles(viewer, ['chi_xem'])
  const page = viewer.page
  await page.goto('/my-drive')
  await page.waitForLoadState('networkidle')
  await page.getByRole('main').getByRole('button', { name: /Mới$/ }).first().click()
  await page.getByRole('menuitem', { name: /Thư mục/ }).click()
  await page.getByRole('dialog').getByRole('textbox').fill(`Của Chỉ Xem ${stamp}`)
  await page.getByRole('dialog').getByRole('button', { name: /Tạo|Đồng ý|OK/ }).click()
  await expect(page.getByRole('row', { name: new RegExp(`Của Chỉ Xem ${stamp}`) })).toBeVisible()
  const listed = await (await viewer.api.get(`/api/v1/workspaces/${viewer.ws}/items`, { params: { q: stamp } })).json()
  const items = ((listed.items ?? []) as { type: string; id: string }[]).map((i) => ({ type: i.type, id: i.id }))
  if (items.length) {
    await viewer.api.post('/api/v1/items/delete', { data: { items } })
    for (let i = 0; i < 2; i++) await viewer.api.post('/api/v1/trash/purge', { data: items })
  }
  await viewer.context.close()
})

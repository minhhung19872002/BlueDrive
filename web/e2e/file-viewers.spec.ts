import { expect, test } from '@playwright/test'
import { CSRF } from './blueid'

/** OneDrive's "file viewers": the info panel of a file one may edit lists who opened it (opening it oneself counts). */
test('the info panel lists the people who opened the file', async ({ page }) => {
  await page.goto('/')
  const headers = { ...CSRF, 'Content-Type': 'application/json' }
  const me = await (await page.request.get('/api/v1/auth/me')).json()
  const created = await page.request.post('/api/v1/office/new', {
    headers, data: { workspaceId: me.personalWorkspaceId, folderId: null, kind: 'docx', name: `Viewers e2e ${Date.now()}` },
  })
  expect(created.ok(), await created.text()).toBeTruthy()
  const id = ((await created.json()) as { fileId: string }).fileId
  try {
    await page.goto(`/files/${id}`)
    await page.getByRole('button', { name: /^(Thông tin|Info|Details)$/, pressed: false }).click()
    const section = page.getByTestId('file-viewers')
    await expect(section).toBeVisible()
    await expect(section.getByText(/Người đã mở tệp|People who opened this file/)).toBeVisible()
    await expect(section.getByText(me.fullName as string)).toBeVisible()
  } finally {
    const items = [{ type: 'file', id }]
    await page.request.post('/api/v1/items/delete', { headers, data: { items } })
    for (let i = 0; i < 2; i++) await page.request.post('/api/v1/trash/purge', { headers, data: items })
  }
})

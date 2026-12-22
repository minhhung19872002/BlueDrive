import { expect, test } from '@playwright/test'
import { IDS, mockApi } from './mockApi'

/** SP-181 — the rule editor of a library: a rule may set a column instead of (or besides) notifying people. */
test('a library rule can set a column without notifying anyone', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  const column = (key: string, name: string, over: object = {}) => ({
    id: key, libraryId: IDS.workspace, name, key, type: 'choice', required: false, unique: false, defaultValue: null, validation: null,
    validationMessage: null, choices: ['Draft', 'Approved'], catalogId: null, sortOrder: 0, ...over,
  })
  const columns = [column('status', 'Status'), column('number', 'Number', { type: 'text', choices: [], unique: true })]
  const rule = {
    id: 'r1', name: 'New files are drafts', trigger: 'file_added', columnKey: null, equalsText: null, people: [], email: true, enabled: true,
    setColumnKey: 'status', setValue: 'Draft',
  }
  const saved: Record<string, unknown>[] = []
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.route(/\/api\/v1\/workspaces\/[^/]+$/, (r) =>
    r.fulfill({ json: { id: IDS.workspace, name: 'Projects', type: 'group', myRole: 'owner', memberCount: 1, usedBytes: 0, quotaBytes: null, isLocked: false } }))
  await page.route(/\/libraries$/, (r) => r.fulfill({ json: [{ id: IDS.workspace, workspaceId: IDS.workspace, name: 'Documents', isDefault: true, canManage: true }] }))
  await page.route(/\/libraries\/[^/]+\/items\b/, (r) =>
    r.fulfill({ json: { items: [], total: 0, page: 1, pageSize: 20, columns, view: { id: '', name: 'All', columns: ['name', 'status'], canEdit: false } } }))
  await page.route(/\/libraries\/[^/]+\/rules\b/, (r) => {
    if (r.request().method() === 'GET') return r.fulfill({ json: [rule] })
    saved.push(r.request().postDataJSON() as Record<string, unknown>)
    return r.fulfill({ json: rule })
  })

  await page.setViewportSize({ width: 1366, height: 900 })
  await page.goto(`/workspaces/${IDS.workspace}?tab=library`)
  await page.getByRole('button', { name: 'Rules' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByText('A new file is added → set "Status" to "Draft"')).toBeVisible()

  await dialog.getByRole('button', { name: 'New rule' }).click()
  const save = dialog.getByRole('button', { name: 'Save' })
  await dialog.locator('input[type="text"]').first().fill('Drafts')
  await expect(save).toBeDisabled()
  await dialog.getByRole('combobox', { name: 'Set column' }).click()
  // A column of unique values cannot be given one value on many files: it is not offered.
  await expect(page.locator('.ant-select-item-option')).toHaveText(['Status'])
  await page.locator('.ant-select-item-option', { hasText: 'Status' }).click()
  await dialog.getByRole('combobox', { name: 'Status' }).click()
  await page.locator('.ant-select-item-option:visible', { hasText: 'Draft' }).click()

  await save.click()
  await expect.poll(() => saved.length).toBe(1)
  expect(saved[0]).toMatchObject({ name: 'Drafts', trigger: 'file_added', userIds: [], setColumnKey: 'status', setValue: 'Draft' })
})

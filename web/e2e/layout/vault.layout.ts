import { expect, test } from '@playwright/test'
import { IDS, mockApi } from './mockApi'

const VAULT = '77777777-7777-4777-8777-777777777777'

/** OD-013 — the Personal Vault is set up and opened by signing in again, works like a drive without sharing, and locks. */
test('the Personal Vault opens after a two-step sign-in and locks again', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  let state: { workspaceId: string | null; open: boolean; expiresAt: string | null } = { workspaceId: null, open: false, expiresAt: null }
  let steps = 1
  const signIns: URL[] = []
  await page.route(/\/api\/v1\/vault(\/\w+)?$/, (r) => {
    const action = r.request().url().split('/vault')[1]
    if (action === '/open') {
      if (steps < 2) return r.fulfill({ status: 403, json: { status: 403, code: 'vault_sign_in', detail: 'Sign in again.' } })
      state = { workspaceId: VAULT, open: true, expiresAt: new Date(Date.now() + 20 * 60_000).toISOString() }
    }
    if (action === '/lock') state = { ...state, open: false, expiresAt: null }
    return r.fulfill({ json: state })
  })
  // BlueID: sends the browser back to the page it came from.
  await page.route(/\/api\/v1\/auth\/signin\?/, (r) => {
    const url = new URL(r.request().url())
    signIns.push(url)
    return r.fulfill({ status: 302, headers: { location: url.searchParams.get('returnUrl')! } })
  })
  const access = { canView: true, canDownload: true, canUpload: true, canEdit: true, canDelete: true, canShare: false, canManage: false, workspaceLocked: false }
  const file = {
    id: IDS.file, type: 'file', name: 'passport.docx', workspaceId: VAULT, folderId: null, parentId: null, extension: 'docx', mimeType: 'application/msword', mediaType: 'document',
    sizeBytes: 10, createdAt: '2026-01-01T00:00:00Z', updatedAt: null, isStarred: false, hasThumbnail: false, contentBlocked: false, watermark: false, access, location: [],
  }
  let listed = 0
  await page.route(new RegExp(`/workspaces/${VAULT}/folder-info`), (r) =>
    r.fulfill({
      json: {
        id: null, name: 'Kho cá nhân', workspaceId: VAULT, workspaceName: 'Kho cá nhân', workspaceType: 'vault', parentId: null, requiresApproval: false,
        breakInheritance: false, breadcrumb: [{ id: null, name: 'Kho cá nhân' }], access,
      },
    }))
  await page.route(new RegExp(`/workspaces/${VAULT}/items`), (r) => {
    listed++
    return r.fulfill({ json: { items: [file], total: 1, page: 1, pageSize: 50 } })
  })
  await page.route(/\/pinned\?|\/pinned$/, (r) => r.fulfill({ json: [] }))

  await page.goto('/my-drive')
  await page.getByRole('link', { name: 'Personal Vault' }).click()
  await expect(page.getByText('Opens only after you sign in again with two-step verification.')).toBeVisible()

  // A sign-in with one step only: said so, and not asked again in a loop.
  await page.getByRole('button', { name: 'Set up' }).click()
  await expect(page.getByText("You weren't signed in with two-step verification.", { exact: false })).toBeVisible({ timeout: 20_000 })
  expect(signIns.map((u) => u.searchParams.get('twoSteps'))).toEqual(['true'])
  expect(listed).toBe(0)

  steps = 2
  await page.getByRole('button', { name: 'Set up' }).click()
  await expect(page.getByText('passport.docx').first()).toBeVisible({ timeout: 20_000 })
  expect(signIns).toHaveLength(2)
  await expect(page).toHaveURL(/\/vault$/)
  await expect(page.getByText(/Locks at \d\d:\d\d/)).toBeVisible()
  await expect(page.locator('.bd-explorer-breadcrumb')).toHaveText('Personal Vault')

  // Nothing here is shared or opened outside the browser.
  await page.getByText('passport.docx').first().click({ button: 'right' })
  await expect(page.getByRole('menuitem', { name: 'Move to' })).toBeVisible()
  for (const name of [/^(share-alt )?Share$/, 'Copy link', /\(desktop\)/, /shortcut/i]) await expect(page.getByRole('menuitem', { name })).toHaveCount(0)
  await page.keyboard.press('Escape')
  if (process.env.VAULT_SHOTS) await page.screenshot({ path: `${process.env.VAULT_SHOTS}/open.png` })

  await page.getByRole('button', { name: 'Lock', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Your Personal Vault is locked' })).toBeVisible()
  await expect(page.getByText('passport.docx')).toHaveCount(0)
  if (process.env.VAULT_SHOTS) await page.screenshot({ path: `${process.env.VAULT_SHOTS}/locked.png` })
  await page.goto('/my-drive')
  await expect(page.getByRole('link', { name: 'Personal Vault' })).toContainText('Locked')
  if (process.env.VAULT_SHOTS) await page.screenshot({ path: `${process.env.VAULT_SHOTS}/tile.png` })
})

test('the Personal Vault is taken off the screen when its time runs out', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const until = Date.now() + 12_000
  await page.route(/\/api\/v1\/vault$/, (r) =>
    r.fulfill({ json: Date.now() < until ? { workspaceId: VAULT, open: true, expiresAt: new Date(until).toISOString() } : { workspaceId: VAULT, open: false, expiresAt: null } }))
  await page.goto('/vault')
  await expect(page.getByRole('button', { name: 'Lock', exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Your Personal Vault is locked' })).toBeVisible({ timeout: 20_000 })
})

test('a clock that runs ahead does not lock the Personal Vault or reload it over and over', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  let asked = 0
  const expiresAt = new Date(Date.now() - 60 * 60_000).toISOString()
  await page.route(/\/api\/v1\/vault$/, (r) => {
    asked++
    return r.fulfill({ json: { workspaceId: VAULT, open: true, expiresAt } })
  })
  await page.goto('/vault')
  await expect(page.getByRole('button', { name: 'Lock', exact: true })).toBeVisible()
  await page.waitForTimeout(3_000)
  await expect(page.getByRole('button', { name: 'Lock', exact: true })).toBeVisible()
  expect(asked).toBeLessThan(5)
})

import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

/** OD-182 — a case: the conditions typed are what is saved, nothing is searched before asking, and what is found can be exported. */
test('a case is searched with the conditions typed and exported', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const person = { id: 'u1', username: 'lan', fullName: 'Lan Tran', organizationName: null }
  const detail = {
    id: 'c1', name: 'Contract dispute', description: '', users: [person], workspaces: [], createdAt: '2026-12-01T02:00:00Z', createdByName: 'Admin', closedAt: null, closedByName: null, holds: [], exports: [],
    query: { keywords: '', userIds: ['u1'], workspaceIds: [], from: null, to: null, extensions: [], includeDeleted: true },
  }
  let saved: { query?: Record<string, unknown> } | undefined
  let searches = 0
  let exported: unknown
  await page.route(/\/ediscovery\/cases\/c1$/, (r) => {
    if (r.request().method() === 'GET') return r.fulfill({ json: detail })
    saved = r.request().postDataJSON()
    return r.fulfill({ status: 204 })
  })
  await page.route(/\/ediscovery\/cases\/c1\/results/, (r) => {
    searches++
    const hit = { fileId: 'f1', name: 'Contract.docx', path: 'Legal/2026', workspaceName: 'Drive', ownerName: 'Lan Tran (lan)', modifiedByName: null, sizeBytes: 2048, createdAt: '2026-11-01T02:00:00Z', modifiedAt: '2026-11-02T02:00:00Z', location: 'trash' }
    return r.fulfill({ json: { items: [hit], total: 1, totalBytes: 2048, page: 1, pageSize: 50 } })
  })
  await page.route(/\/ediscovery\/cases\/c1\/exports$/, (r) => {
    exported = r.request().postDataJSON()
    return r.fulfill({ json: {} })
  })
  await page.goto('/admin/ediscovery/c1')
  await expect(page.getByText('Lan Tran (lan)')).toBeVisible()
  expect(searches).toBe(0)
  await page.getByLabel('Keywords').fill('contract acme\nterminat*')
  await page.getByRole('button', { name: 'Search', exact: true }).last().click()
  const row = page.getByRole('row', { name: /Contract\.docx/ })
  await expect(row.getByText('In the trash')).toBeVisible()
  expect(saved?.query).toMatchObject({ keywords: 'contract acme\nterminat*', userIds: ['u1'], includeDeleted: true, from: null })
  await page.getByRole('checkbox', { name: 'Include older file versions' }).check()
  await page.getByRole('button', { name: 'Export', exact: true }).click()
  await expect.poll(() => exported).toEqual({ includeVersions: true })
})

import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

const row = {
  id: 's1', title: 'Project Alpha', alias: 'alpha', type: 'team', isHub: false, isHomeSite: false, usedBytes: 0, quotaBytes: 1073741824, lastActivityAt: '2026-12-20T02:00:00Z',
  owners: ['An Nguyen'], externalSharing: 'anyone', lockState: 'none', createdAt: '2026-12-01T02:00:00Z', spaceId: 'w1',
  accessGroups: [{ id: 'g1', name: 'Board of directors' }], restrictDiscovery: false,
}

/** SP-310 — an administrator limits a site to groups and keeps it out of organisation-wide search. */
test('a site is restricted to groups from the admin centre', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.route(/\/api\/v1\/sites\/admin\/sites\?/, (r) => r.fulfill({ json: { items: [row], total: 1, page: 1, pageSize: 50 } }))
  const saved: unknown[] = []
  await page.route(/\/api\/v1\/sites\/admin\/sites\/s1\/restriction$/, (r) => {
    saved.push(r.request().postDataJSON())
    return r.fulfill({ status: 204 })
  })
  await page.goto('/sites/admin/sites')
  await page.getByRole('button', { name: 'Project Alpha' }).click()
  await expect(page.getByText('Board of directors')).toBeVisible()
  await page.getByRole('checkbox', { name: /Keep out of organization-wide search/ }).check()
  await page.getByRole('button', { name: 'Save restriction' }).click()
  await expect.poll(() => saved.length).toBe(1)
  expect(saved[0]).toEqual({ groupIds: ['g1'], restrictDiscovery: true })
})

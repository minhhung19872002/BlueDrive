import { expect, test } from '@playwright/test'
import { IDS, mockApi } from './mockApi'

/** SP-047 — a hub owner sees the sites waiting to join and answers them. */
test('a hub owner approves and declines sites that ask to join', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  let waiting = ['Accounts', 'Warehouse'].map((siteTitle, i) => ({
    id: `r${i}`, siteId: `s${i}`, siteTitle, siteAlias: siteTitle.toLowerCase(), hubId: 'hub', hubTitle: 'Head office', requesterName: 'An Nguyen', createdAt: '2026-12-20T03:00:00Z',
  }))
  const decisions: unknown[] = []
  await page.route(/\/api\/v1\/hubs\/[^/]+\/join-requests$/, (r) => r.fulfill({ json: waiting }))
  await page.route(/\/join-requests\/[^/]+\/decision$/, (r) => {
    const id = r.request().url().split('/').at(-2)
    decisions.push({ id, ...(r.request().postDataJSON() as object) })
    waiting = waiting.filter((w) => w.id !== id)
    return r.fulfill({ status: 204 })
  })
  await page.setViewportSize({ width: 1366, height: 900 })
  await page.goto(`/sites/${IDS.site}/settings?tab=hub`)
  const row = (name: string) => page.locator('.bd-list-item', { hasText: name })
  await row('Accounts').getByRole('button', { name: 'Approve' }).click()
  await expect(row('Accounts')).toHaveCount(0)
  await row('Warehouse').getByRole('button', { name: 'Decline' }).click()
  await page.getByRole('textbox', { name: 'Reason (sent to who asked)' }).fill('Wrong division')
  await page.getByRole('dialog').getByRole('button', { name: 'Decline' }).click()
  await expect(row('Warehouse')).toHaveCount(0)
  expect(decisions).toEqual([{ id: 'r0', approve: true }, { id: 'r1', approve: false, note: 'Wrong division' }])
})

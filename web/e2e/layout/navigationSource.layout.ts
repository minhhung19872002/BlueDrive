import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

const store = [{ id: 'g', name: 'Corporate', description: null, managerIds: [], contributorIds: [], people: [], canManage: false, canEditGroup: false, canEditManagers: false, siteId: null, sets: [{ id: 'set1', name: 'Main menu', description: null, labels: null, customSort: true, termCount: 3 }] }]

/** SP-284 — the site's navigation is taken from a term set, and back. */
test('the site navigation is taken from a term set', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.route(/\/api\/v1\/term-store/, (r) => r.fulfill({ json: store }))
  const sent: unknown[] = []
  await page.route(/\/navigation-source$/, (r) => {
    sent.push(r.request().postDataJSON())
    return r.fulfill({ status: 204 })
  })
  await page.goto('/sites/alpha')
  await page.locator('.bs-nav-edit').click()
  const panel = page.getByRole('dialog', { name: 'Edit site navigation' })
  // The sample site already takes its links from a term set: back to its own first.
  await expect(panel.getByRole('combobox', { name: 'Term set' })).toBeVisible()
  await panel.getByText('Edited here', { exact: true }).click()
  await expect(panel.getByRole('button', { name: 'Add link' })).toBeVisible()
  await expect.poll(() => sent).toEqual([{ termSetId: null }])
  await panel.getByText('From a term set', { exact: true }).click()
  await expect(panel.getByRole('button', { name: 'Add link' })).toBeHidden()
  await panel.getByRole('combobox', { name: 'Term set' }).click()
  await page.locator('.ant-select-item-option', { hasText: 'Main menu' }).click()
  await expect.poll(() => sent).toEqual([{ termSetId: null }, { termSetId: 'set1' }])
})

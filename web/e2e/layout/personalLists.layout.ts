import { expect, test } from '@playwright/test'
import { mockApi, siteSample } from './mockApi'

/** SP-231 — a personal list is made from "My lists", without a site around it. */
test('a personal list is created from My lists and shown without a site', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const row = { id: 'l1', title: 'Books to read', description: null, template: 'custom', itemCount: 3, updatedAt: null, siteId: 'p1', siteTitle: 'Ann Lee', siteAlias: 'personal-1', visitedAt: null, isFavorite: false, isPersonal: true }
  await page.route(/\/api\/v1\/lists\/personal$/, (r) => r.fulfill({ json: [row] }))
  await page.route(/\/api\/v1\/lists\/personal\/site$/, (r) => r.fulfill({ json: { id: 'p1', alias: 'personal-1' } }))
  const created: unknown[] = []
  await page.route(/\/api\/v1\/sites\/p1\/lists$/, (r) => {
    created.push(r.request().postDataJSON())
    return r.fulfill({ json: { id: 'l2' } })
  })
  await page.route(/\/api\/v1\/sites\/by-alias\/personal-1/, (r) => r.fulfill({ json: { site: { ...siteSample, id: 'p1', alias: 'personal-1', isPersonal: true }, redirectTo: null } }))
  await page.goto('/lists')
  await expect(page.getByRole('heading', { name: 'Personal lists' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Books to read' })).toBeVisible()
  await page.getByRole('button', { name: 'New list' }).click()
  const dialog = page.getByRole('dialog', { name: 'New list' })
  await expect(dialog.getByText('Show in site navigation')).toBeHidden()
  await dialog.getByRole('textbox').first().fill('Gifts')
  await dialog.getByRole('button', { name: 'Create' }).click()
  await expect(page).toHaveURL(/\/sites\/personal-1\/lists\/l2$/)
  await expect(page.getByRole('link', { name: 'My lists' })).toBeVisible()
  await expect(page.locator('.bs-header')).toHaveCount(0)
  expect(created).toEqual([{ title: 'Gifts', template: 'custom', showInNavigation: false }])
})

/** What the delete message promises: a deleted list is found and restored, from "My lists" and from the contents of a site. */
for (const [where, path, source] of [
  ['my lists', '/lists', /\/api\/v1\/lists\/personal\/deleted$/],
  ['a site', '/sites/alpha/contents', /\/api\/v1\/sites\/[^/]+\/lists\/deleted$/],
] as const)
  test(`a deleted list is restored from ${where}`, async ({ page }) => {
    page.setDefaultTimeout(15_000)
    await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
    await mockApi(page)
    let deleted = [{ id: 'l9', title: 'Old contacts', description: null, template: 'custom', itemCount: 12, updatedAt: '2026-12-20T03:00:00Z', showInNavigation: false }]
    await page.route(source, (r) => r.fulfill({ json: deleted }))
    await page.route(/\/api\/v1\/lists\/l9\/restore$/, (r) => {
      deleted = []
      return r.fulfill({ status: 204 })
    })
    await page.goto(path)
    await page.getByRole('button', { name: 'Deleted lists' }).click()
    const dialog = page.getByRole('dialog', { name: 'Deleted lists' })
    await dialog.getByRole('row', { name: /Old contacts/ }).getByRole('button', { name: 'Restore' }).click()
    await expect(dialog.getByText('Old contacts')).toHaveCount(0)
    await expect(page.getByText('Restored', { exact: true })).toBeVisible()
  })

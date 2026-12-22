import { expect, test, type Page } from '@playwright/test'
import { mockApi } from './mockApi'

/** SP-026 — SharePoint's app bar: my sites, my news, my files and my lists from any screen, beside the global navigation. */
async function open(page: Page, globalNavigation: object) {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.route(/\/api\/v1\/global-navigation\b/, (r) => r.fulfill({ json: globalNavigation }))
  await page.route(/\/api\/v1\/sites\?/, (r) => {
    const kind = new URL(r.request().url()).searchParams.get('kind')
    return r.fulfill({ json: [{ id: `${kind}-1`, alias: `${kind}-site`, title: `A ${kind} site`, type: 'team' }] })
  })
  await page.route(/\/api\/v1\/news\?/, (r) =>
    r.fulfill({ json: [{ pageId: 'p1', siteId: 's1', siteAlias: 'office', siteTitle: 'Office', title: 'Lunar new year holidays', isLink: false, publishedAt: '2026-12-20T03:00:00Z' }] }))
  await page.route(/\/api\/v1\/recent\?/, (r) => r.fulfill({ json: [{ id: 'f1', type: 'file', name: 'Budget.xlsx', createdAt: '2026-12-20T03:00:00Z' }] }))
  await page.goto('/my-drive')
  await page.getByRole('button', { name: 'My sites, news and files' }).click()
  return page.getByRole('dialog')
}

test('the app bar shows my sites, news, files and lists without a home site', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 740 })
  const bar = await open(page, { homeSiteId: null, homeSiteAlias: null, homeSiteTitle: null, nodes: [] })
  await expect(bar.getByRole('tab', { name: 'Global navigation' })).toHaveCount(0)
  await expect(bar.getByRole('link', { name: 'A frequent site' })).toHaveAttribute('href', '/sites/frequent-site')
  await expect(bar.getByRole('link', { name: 'A followed site' })).toBeVisible()

  // A narrow screen: the drawer fits and does not scroll sideways.
  expect(await bar.evaluate((e) => e.scrollWidth <= e.clientWidth && e.getBoundingClientRect().right <= innerWidth)).toBe(true)
  await bar.getByRole('tab', { name: 'My news' }).click()
  await expect(bar.getByRole('link', { name: 'Lunar new year holidays' })).toHaveAttribute('href', '/sites/office/pages/p1')
  await bar.getByRole('tab', { name: 'My files' }).click()
  await expect(bar.getByRole('link', { name: 'Budget.xlsx' })).toHaveAttribute('href', '/files/f1')
  // Following a link closes the bar.
  await bar.getByRole('link', { name: 'See all' }).click()
  await expect(page).toHaveURL(/\/recent$/)
  await expect(bar).toBeHidden()
})

test('the global navigation comes first when the organisation has a home site', async ({ page }) => {
  await page.setViewportSize({ width: 1366, height: 768 })
  const node = { id: 'n1', title: 'Handbook', targetKind: 'url', url: '/sites/handbook', openInNewTab: false, children: [] }
  const bar = await open(page, { homeSiteId: 'h1', homeSiteAlias: 'home', homeSiteTitle: 'Intranet', nodes: [node] })
  await expect(bar.getByRole('tab', { name: 'Global navigation' })).toHaveAttribute('aria-selected', 'true')
  await expect(bar.getByRole('link', { name: 'Intranet' })).toBeVisible()
  await bar.getByRole('menuitem', { name: 'Handbook' }).click()
  await expect(page).toHaveURL(/\/sites\/handbook$/)
  await expect(bar).toBeHidden()
})

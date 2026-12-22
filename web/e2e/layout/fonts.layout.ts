import { expect, test } from '@playwright/test'
import { IDS, mockApi, siteSample } from './mockApi'

/** SP-025 — "Change the look" has font packages and the organisation's fonts; the headings of the site use the choice. */
test('a site takes a font package and a font of the organisation', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.route(/\/api\/v1\/org-assets\?/, (r) => r.fulfill({ json: [{ id: 'brand-font', name: 'Brand.woff2', extension: 'woff2', mediaType: 'other', libraryId: 'l', modifiedAt: '2026-12-20T03:00:00Z' }] }))
  let fonts: Record<string, unknown> = { package: 'default' }
  await page.route(/\/api\/v1\/sites\/by-alias\//, (r) => r.fulfill({ json: { site: { ...siteSample, hub: null, fonts }, redirectTo: null } }))
  await page.route(/\/api\/v1\/sites\/[^/]+\/look$/, (r) => {
    fonts = (r.request().postDataJSON() as { fonts: Record<string, unknown> }).fonts
    return r.fulfill({ status: 204 })
  })
  await page.setViewportSize({ width: 1366, height: 900 })
  await page.goto(`/sites/${IDS.site}/settings?tab=look`)
  await page.getByRole('combobox', { name: 'Font package' }).click()
  await page.locator('.ant-select-item-option', { hasText: 'Serif headings' }).click()
  await expect(page.getByText('Heading sample')).toHaveCSS('font-family', /^Georgia/)
  await page.getByRole('combobox', { name: 'Heading font of the organisation' }).click()
  await page.locator('.ant-select-item-option', { hasText: 'Brand.woff2' }).click()
  await expect(page.getByText('Heading sample')).toHaveCSS('font-family', /site-font-brand-font.*Georgia/)
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await expect.poll(() => fonts).toMatchObject({ package: 'serif_headings', headingFileId: 'brand-font' })
  // The site's own headings use it at once.
  await expect(page.locator('.bs-site').first()).toHaveCSS('--site-heading-font', /site-font-brand-font/)
})

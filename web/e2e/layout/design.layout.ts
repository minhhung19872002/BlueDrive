import { expect, test } from '@playwright/test'
import { IDS, mockApi } from './mockApi'

const PIXEL = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=='

/** OD-126 — a Photoshop file shows the picture the server made of it; without one, the "no preview" page. */
test('the viewer shows the preview of a design file', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.setViewportSize({ width: 1366, height: 900 })
  const isDetail = (url: string) => new URL(url).pathname === `/api/v1/files/${IDS.file}`
  const first = page.waitForResponse((r) => isDetail(r.url()))
  await page.goto(`/files/${IDS.file}`)
  const sample = (await (await first).json()) as object
  let previewUrl: string | null = '/api/v1/content/design-preview'
  await page.route((url) => isDetail(url.href), (r) =>
    r.fulfill({ json: { ...sample, name: 'Poster.psd', extension: 'psd', mimeType: 'image/vnd.adobe.photoshop', mediaType: 'design', contentBlocked: false, watermark: false, previewUrl, thumbnailUrl: null } }))
  await page.route('**/api/v1/content/design-preview', (r) => r.fulfill({ contentType: 'image/png', body: Buffer.from(PIXEL, 'base64') }))
  await page.reload()
  await expect(page.locator('.bd-viewer-stage img[src*="design-preview"]')).toBeVisible()
  await expect(page.locator('.bd-viewer-stage .ant-result')).toHaveCount(0)

  previewUrl = null
  await page.reload()
  await expect(page.locator('.bd-viewer-stage .ant-result')).toBeVisible()
})

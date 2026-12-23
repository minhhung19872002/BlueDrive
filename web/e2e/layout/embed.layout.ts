import { createServer } from 'node:http'
import type { AddressInfo } from 'node:net'
import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

/** OD-052 — the code that shows a public link inside another site, and what that site's page shows. */
const FILE = '11111111-1111-1111-1111-111111111111'
const PIXEL = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64')

test('the share dialog gives the code for a public link', async ({ page, baseURL }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  let scope = 'existing'
  await page.route(/\/api\/v1\/share-links\?/, (r) =>
    r.fulfill({
      json: [{ id: 'l', url: '/s/tok', status: 'active', scope, levelId: null, levelName: 'Viewer', allowDownload: true, allowEdit: false, requireLogin: scope !== 'anyone', people: [], createdAt: '2026-01-01T00:00:00Z', expiresAt: null, maxAccessCount: null, accessCount: 0 }],
    }))
  await page.route(new RegExp(`/api/v1/files/${FILE}(\\?|$)`), (r) =>
    r.fulfill({
      json: {
        id: FILE, name: 'beach.png', workspaceId: 'w', folderId: 'd', extension: 'png', mimeType: 'image/png', mediaType: 'image', sizeBytes: 70, access: { canDownload: true, canEdit: true, workspaceLocked: false },
        contentBlocked: false, watermark: false, isStarred: false, tags: [], path: [], catalogs: [], previewUrl: null, thumbnailUrl: null, scanStatus: 'clean', versions: [],
      },
    }))

  await page.goto(`/files/${FILE}`)
  await page.getByRole('button', { name: 'Share' }).click()
  await expect(page.getByRole('button', { name: 'QR' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Embed' })).toHaveCount(0)

  scope = 'anyone'
  await page.reload()
  await page.getByRole('button', { name: 'Share' }).click()
  await page.getByRole('button', { name: 'Embed' }).click()
  const dialog = page.getByRole('dialog', { name: 'Embed' })
  const code = dialog.getByRole('textbox', { name: 'Code' })
  await expect(code).toHaveValue(`<iframe src="${baseURL}/embed/tok" width="610" height="367" style="border:0" loading="lazy" allowfullscreen></iframe>`)
  // A click while the list is still unfolding can miss (CI): choose again until it took.
  await expect(async () => {
    const option = page.locator('.ant-select-item-option', { hasText: 'Full width' })
    if (!(await option.isVisible())) await dialog.getByRole('combobox', { name: 'Size' }).click()
    await option.click({ timeout: 2_000 })
    await expect(code).toHaveValue(/width="100%" height="480"/, { timeout: 1_000 })
  }).toPass({ timeout: 15_000 })
})

test('another site shows the file, with a way to BlueDrive in a tab of its own', async ({ page, baseURL }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => {
    if (window.top !== window) localStorage.setItem('bd.language', 'en')
  })
  await mockApi(page)
  await page.route(/\/api\/v1\/public\/s\/tok$/, (r) =>
    r.fulfill({
      json: { name: 'A very long name of a picture taken at the beach in the summer of last year.png', resourceType: 'file', extension: 'png', mimeType: 'image/png', mediaType: 'image', sizeBytes: 70, sharedByName: 'An', organizationName: null, expiresAt: null, requireLogin: false },
    }))
  await page.route(/\/api\/v1\/public\/s\/tok\/open/, (r) => r.fulfill({ json: { accessToken: 'a', allowDownload: false } }))
  const asked: string[] = []
  await page.route(/\/api\/v1\/public\/s\/tok\/content/, (r) => {
    asked.push(r.request().url())
    return r.fulfill({ contentType: 'image/png', body: PIXEL })
  })
  // A server of its own, not a mocked address: Chromium keeps pages it takes for the internet from framing this machine.
  const blog = createServer((_, res) => {
    res.setHeader('Content-Type', 'text/html')
    res.end(`<iframe src="${baseURL}/embed/tok" width="476" height="288" style="border:0"></iframe>`)
  })
  await new Promise<void>((ready) => blog.listen(0, 'localhost', ready))
  await page.goto(`http://localhost:${(blog.address() as AddressInfo).port}/`)
  const frame = page.frameLocator('iframe')
  await expect(frame.getByRole('img', { name: /A very long name/ })).toBeVisible()
  expect(new URL(asked[0]).searchParams.get('embed')).toBe('true')
  const open = frame.getByRole('link', { name: 'Open in BlueDrive' })
  await expect(open).toHaveAttribute('href', '/s/tok')
  await expect(open).toHaveAttribute('target', '_blank')
  // The picture and the bar fit the frame: nothing to scroll.
  const size = await frame.locator('html').evaluate((e) => [e.scrollWidth, e.clientWidth, e.scrollHeight, e.clientHeight])
  expect(size[0]).toBeLessThanOrEqual(size[1])
  expect(size[2]).toBeLessThanOrEqual(size[3])
  blog.close()
})

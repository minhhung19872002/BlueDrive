import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

const FILE = '11111111-1111-1111-1111-111111111111'

/** OD-142 — the details of a picture say what it shows; a label finds the pictures like it, a wrong one is taken off. */
for (const [name, width, canEdit] of [['someone who may edit, on a desktop', 1440, true], ['someone who may only view, on a phone', 390, false]] as const)
  test(`the labels of a picture for ${name}`, async ({ page }) => {
    page.setDefaultTimeout(15_000)
    await page.setViewportSize({ width, height: 900 })
    await page.addInitScript(() => localStorage.setItem('bd.language', 'vi'))
    await mockApi(page)
    let labels = [{ code: 'beach', en: 'beach', vi: 'bãi biển' }, { code: 'sunset', en: 'sunset', vi: 'hoàng hôn' }]
    await page.route(new RegExp(`/api/v1/files/${FILE}(\\?|$)`), (r) =>
      r.fulfill({
        json: {
          id: FILE, name: 'IMG_0001.jpg', workspaceId: 'w', folderId: 'd', extension: 'jpg', mimeType: 'image/jpeg', mediaType: 'image', sizeBytes: 1000,
          access: { canDownload: true, workspaceLocked: false, canEdit }, contentBlocked: false, watermark: false, isStarred: false, tags: [], path: [], location: [], catalogs: [],
          previewUrl: null, thumbnailUrl: null, scanStatus: 'clean', versions: [{ id: 'v1', versionNo: 1, isCurrent: true }], pictureLabels: labels,
        },
      }))
    const removed: string[] = []
    await page.route(/\/picture-labels\//, (r) => {
      const code = r.request().url().split('/').at(-1)!
      removed.push(`${r.request().method()} ${code}`)
      labels = labels.filter((l) => l.code !== code)
      return r.fulfill({ status: 204 })
    })
    await page.goto(`/files/${FILE}`)
    const beach = page.getByRole('link', { name: 'bãi biển', exact: true })
    if (!(await beach.isVisible().catch(() => false))) {
      const info = page.getByRole('button', { name: /Thông tin|Chi tiết/ }).first()
      await expect(beach.or(info).first()).toBeVisible()
      if (!(await beach.isVisible())) await info.click()
    }
    await expect(beach).toHaveAttribute('href', '/search?q=b%C3%A3i%20bi%E1%BB%83n')
    if (process.env.LABEL_SHOT) await page.screenshot({ path: `${process.env.LABEL_SHOT}/labels-${width}.png` })
    const remove = page.getByRole('button', { name: 'Bỏ "bãi biển"' })
    if (!canEdit) return expect(remove).toHaveCount(0)
    await remove.click()
    await expect(beach).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'hoàng hôn' })).toBeVisible()
    expect(removed).toEqual(['DELETE beach'])
  })

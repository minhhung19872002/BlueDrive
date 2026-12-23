import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

const PAGE = '/sites/alpha/pages/33333333-3333-4333-8333-333333333333?edit=1'
const image = (id: number, title: string) => ({
  id, title, creator: 'Lan', license: 'CC0', pageUrl: 'https://commons.wikimedia.org/', width: 4000, height: 3000, thumbnailUrl: `https://upload.wikimedia.org/${id}.jpg`,
})

/** SP-092 — the image picker: pictures of BlueDrive, of the web (when turned on) and of the organisation; the one chosen is copied into the site. */
for (const [name, width] of [['desktop', 1440], ['phone', 390]] as const)
  test(`an image is chosen from the stock images and from the web on a ${name}`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 })
    await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
    await mockApi(page)
    const content = { schemaVersion: 1, sections: [{ id: 's1', layout: 'one', columns: [{ webParts: [{ id: 'img', type: 'image', props: {} }] }] }] }
    await page.route(/\/api\/v1\/pages\/[^/]+\/live$/, (r) => r.fulfill({ json: { epoch: 1, updates: [], content, title: 'Project' } }))
    await page.route(/\/api\/v1\/web-images\/status$/, (r) => r.fulfill({ json: { enabled: true } }))
    const searches: string[] = []
    await page.route(/\/api\/v1\/web-images\?/, (r) => {
      const url = new URL(r.request().url())
      searches.push(`${url.searchParams.get('text')}@${url.searchParams.get('offset')}`)
      const first = url.searchParams.get('offset') === '0'
      return r.fulfill({ json: first ? { items: [image(1, 'Lake: "north" shore'), image(2, 'A lake with a very long name that has to be cut to fit')], next: 24 } : { items: [image(3, 'Another lake')], next: null } })
    })
    const picture = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64')
    await page.route(/\/api\/v1\/web-images\/(thumbnail|\d+\/content)/, (r) => r.fulfill({ body: picture, contentType: 'image/png' }))
    const uploads: string[] = []
    await page.route(/\/api\/v1\/files\/upload$/, (r) => {
      uploads.push(/filename="([^"]+)"/.exec(r.request().postDataBuffer()!.toString('latin1'))![1])
      return r.fulfill({ json: { fileId: '55555555-5555-4555-8555-555555555555' } })
    })

    await page.goto(PAGE)
    await page.getByRole('group', { name: 'Image', exact: true }).click({ timeout: 30_000 })
    await page.getByRole('button', { name: 'Choose an image' }).click()
    const dialog = page.getByRole('dialog', { name: 'Choose an image' })
    await expect(dialog.locator('.bs-asset')).toHaveCount(24)
    for (const img of await dialog.locator('.bs-asset img').all()) {
      await img.scrollIntoViewIfNeeded()
      await expect.poll(() => img.evaluate((i: HTMLImageElement) => i.naturalWidth)).toBe(320)
    }
    if (process.env.PICKER_SHOT) await page.screenshot({ path: `${process.env.PICKER_SHOT}/stock-${name}.png` })
    await dialog.getByRole('button', { name: 'Green hills' }).click()
    await expect(dialog).toHaveCount(0)
    expect(uploads).toEqual(['Green hills.webp'])

    await page.getByRole('button', { name: 'Choose an image' }).click()
    await dialog.getByRole('tab', { name: 'Web search' }).click()
    const box = dialog.getByRole('searchbox', { name: 'Search for images on the web' })
    await box.fill('lake')
    await box.press('Enter')
    await expect(dialog.getByRole('tabpanel').locator('.bs-asset')).toHaveCount(2)
    await dialog.getByRole('button', { name: 'More' }).click()
    await expect(dialog.getByRole('tabpanel').locator('.bs-asset')).toHaveCount(3)
    expect(searches).toEqual(['lake@0', 'lake@24'])
    if (process.env.PICKER_SHOT) await page.screenshot({ path: `${process.env.PICKER_SHOT}/web-${name}.png` })
    await dialog.getByRole('button', { name: /^Lake: "north" shore/ }).click()
    await expect(dialog).toHaveCount(0)
    expect(uploads[1]).toBe('Lake north shore.png')
  })

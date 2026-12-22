import { expect, test, type Page } from '@playwright/test'
import { mockApi } from './mockApi'

/** OD-136 — turn, crop and colour a picture in the viewer; saved as a new version or as a copy. */
const FILE = '11111111-1111-1111-1111-111111111111'

/** A real 80×40 JPEG, red on the left and blue on the right, with EXIF: turned (orientation 1), date taken, and a "preview" to be blanked. */
async function samplePicture(page: Page): Promise<Buffer> {
  const plain = await page.evaluate(async () => {
    const c = document.createElement('canvas')
    c.width = 80
    c.height = 40
    const ctx = c.getContext('2d')!
    ctx.fillStyle = '#ff0000'
    ctx.fillRect(0, 0, 40, 40)
    ctx.fillStyle = '#0000ff'
    ctx.fillRect(40, 0, 40, 40)
    const blob = await new Promise<Blob>((r) => c.toBlob((b) => r(b!), 'image/jpeg', 1))
    return [...new Uint8Array(await blob.arrayBuffer())]
  })
  // Little-endian TIFF: directory 0 (orientation, pointer to the EXIF directory), EXIF directory (date taken), directory 1 (thumbnail).
  const tiff = Buffer.alloc(140)
  tiff.write('II', 0, 'latin1')
  tiff.writeUInt16LE(42, 2)
  tiff.writeUInt32LE(8, 4)
  const entry = (at: number, tag: number, type: number, count: number, value: number) => {
    tiff.writeUInt16LE(tag, at)
    tiff.writeUInt16LE(type, at + 2)
    tiff.writeUInt32LE(count, at + 4)
    tiff.writeUInt32LE(value, at + 8)
  }
  tiff.writeUInt16LE(2, 8)
  entry(10, 0x0112, 3, 1, 1)
  entry(22, 0x8769, 4, 1, 40)
  tiff.writeUInt32LE(80, 34)
  tiff.writeUInt16LE(1, 40)
  entry(42, 0x9003, 2, 20, 58)
  tiff.write('2024:06:03 10:00:00\0', 58, 'latin1')
  tiff.writeUInt16LE(2, 80)
  entry(82, 0x0201, 4, 1, 120)
  entry(94, 0x0202, 4, 1, 12)
  tiff.write('CROPPED-AWAY', 120, 'latin1')
  const head = Buffer.alloc(10)
  head.writeUInt16BE(0xffe1, 0)
  head.writeUInt16BE(8 + tiff.length, 2)
  head.write('Exif\0\0', 4, 'latin1')
  const jpeg = Buffer.from(plain)
  return Buffer.concat([jpeg.subarray(0, 2), head, tiff, jpeg.subarray(2)])
}

async function openEditor(page: Page, access: { canEdit: boolean }) {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.goto('/')
  const picture = await samplePicture(page)
  await page.route(new RegExp(`/api/v1/files/${FILE}(\\?|$)`), (r) =>
    r.fulfill({
      json: {
        id: FILE, name: 'beach.jpg', workspaceId: 'w', folderId: 'd', extension: 'jpg', mimeType: 'image/jpeg', mediaType: 'image', sizeBytes: picture.length,
        access: { canDownload: true, workspaceLocked: false, ...access }, contentBlocked: false, watermark: false, isStarred: false, tags: [], path: [], catalogs: [],
        previewUrl: null, thumbnailUrl: null, scanStatus: 'clean', versions: [{ id: 'v1', versionNo: 1, isCurrent: true }],
      },
    }))
  await page.route(/\/download-url/, (r) => r.fulfill({ json: { url: '/api/v1/content/picture', expiresAt: '2030-01-01T00:00:00Z', fileName: 'beach.jpg', mimeType: 'image/jpeg', sizeBytes: picture.length } }))
  await page.route(/\/api\/v1\/content\/picture/, (r) => r.fulfill({ contentType: 'image/jpeg', body: picture }))
  // The tus upload: one POST with the metadata, then the bytes.
  const sent: { metadata: Record<string, string>; body: Buffer }[] = []
  await page.route(/\/tus/, (r) => {
    const q = r.request()
    if (q.method() === 'POST') {
      const metadata = Object.fromEntries((q.headers()['upload-metadata'] ?? '').split(',').map((p) => p.trim().split(' ')).map(([k, v]) => [k, Buffer.from(v ?? '', 'base64').toString()]))
      sent.push({ metadata, body: Buffer.alloc(0) })
      return r.fulfill({ status: 201, headers: { Location: `/tus/u${sent.length}`, 'Tus-Resumable': '1.0.0' } })
    }
    const body = q.postDataBuffer() ?? Buffer.alloc(0)
    sent.at(-1)!.body = body
    return r.fulfill({ status: 204, headers: { 'Upload-Offset': String(body.length), 'Tus-Resumable': '1.0.0' } })
  })
  await page.goto(`/files/${FILE}`)
  await expect(page.getByRole('button', { name: 'Share' })).toBeVisible()
  return sent
}

const looksAt = (page: Page, jpeg: Buffer, points: [number, number][]) =>
  page.evaluate(
    async ({ bytes, points }) => {
      const image = await createImageBitmap(new Blob([new Uint8Array(bytes)], { type: 'image/jpeg' }))
      const c = document.createElement('canvas')
      c.width = image.width
      c.height = image.height
      const ctx = c.getContext('2d')!
      ctx.drawImage(image, 0, 0)
      return { width: image.width, height: image.height, colors: points.map(([x, y]) => [...ctx.getImageData(Math.floor(x * image.width), Math.floor(y * image.height), 1, 1).data.slice(0, 3)]) }
    },
    { bytes: [...jpeg], points },
  )

test('a turned and cropped picture becomes a new version and keeps its date', async ({ page }) => {
  const sent = await openEditor(page, { canEdit: true })
  await page.getByRole('button', { name: 'Edit image' }).click()
  const dialog = page.getByRole('dialog', { name: 'Edit beach.jpg' })
  await expect(dialog.getByRole('img', { name: 'beach.jpg' })).toBeVisible()
  await expect(dialog.getByRole('button', { name: 'Save', exact: true })).toBeDisabled()

  // To the right: red (left) goes to the top, blue to the bottom; then the lower half is cut off with the keyboard.
  await dialog.getByRole('button', { name: 'Rotate right' }).click()
  await dialog.getByRole('button', { name: 'Bottom right corner' }).focus()
  for (let i = 0; i < 30; i++) await page.keyboard.press('ArrowUp')
  await dialog.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(dialog).toHaveCount(0)

  await expect.poll(() => sent.at(-1)?.body.length ?? 0).toBeGreaterThan(200)
  const { metadata, body } = sent.at(-1)!
  expect(metadata.targetFileId).toBe(FILE)
  expect(metadata.filename).toBe('beach.jpg')
  const seen = await looksAt(page, body, [[0.5, 0.2], [0.5, 0.8]])
  expect([seen.width, seen.height]).toEqual([40, 32])
  for (const [r, , b] of seen.colors) {
    expect(r).toBeGreaterThan(200)
    expect(b).toBeLessThan(60)
  }
  expect(body.includes('2024:06:03 10:00:00')).toBe(true)
  expect(body.includes('CROPPED-AWAY')).toBe(false)
})

test('a filter saved as a copy leaves the picture alone', async ({ page }) => {
  const sent = await openEditor(page, { canEdit: true })
  await page.getByRole('button', { name: 'Edit image' }).click()
  const dialog = page.getByRole('dialog', { name: 'Edit beach.jpg' })
  await dialog.getByText('Square').click()
  await dialog.getByRole('combobox', { name: 'Filter' }).click()
  await page.locator('.ant-select-item-option', { hasText: 'Black and white' }).click()
  await dialog.getByRole('button', { name: 'Save as copy' }).click()

  await expect.poll(() => sent.at(-1)?.body.length ?? 0).toBeGreaterThan(200)
  const { metadata, body } = sent.at(-1)!
  expect(metadata.targetFileId).toBeUndefined()
  expect(metadata.filename).toBe('beach (edited).jpg')
  const seen = await looksAt(page, body, [[0.2, 0.5], [0.8, 0.5]])
  expect([seen.width, seen.height]).toEqual([40, 40])
  for (const [r, g, b] of seen.colors) expect(Math.max(r, g, b) - Math.min(r, g, b)).toBeLessThan(12)
})

test('the frame is dragged with the mouse, and leaving asks first', async ({ page }) => {
  await openEditor(page, { canEdit: true })
  await page.getByRole('button', { name: 'Edit image' }).click()
  const dialog = page.getByRole('dialog', { name: 'Edit beach.jpg' })
  const frame = dialog.getByRole('group', { name: /Crop area/ })
  // The dialog grows while it opens: measured before it stands still, every distance is off.
  let last = 0
  await expect.poll(async () => {
    const width = (await frame.boundingBox())?.width ?? 0
    const still = width > 0 && width === last
    last = width
    return still
  }, { intervals: [150] }).toBe(true)
  const before = (await frame.boundingBox())!
  const corner = (await dialog.getByRole('button', { name: 'Top left corner' }).boundingBox())!
  await page.mouse.move(corner.x + 8, corner.y + 8)
  await page.mouse.down()
  await page.mouse.move(corner.x + 8 + before.width / 2, corner.y + 8, { steps: 4 })
  await page.mouse.up()
  const after = (await frame.boundingBox())!
  expect(Math.abs(after.width - before.width / 2)).toBeLessThan(3)
  expect(Math.abs(after.x + after.width - before.x - before.width)).toBeLessThan(3)

  await dialog.getByRole('button', { name: 'Close' }).click()
  await page.getByRole('button', { name: 'Discard' }).click()
  await expect(dialog).toHaveCount(0)
})

test('someone who may only view gets no editor', async ({ page }) => {
  await openEditor(page, { canEdit: false })
  await expect(page.getByRole('button', { name: 'Edit image' })).toHaveCount(0)
})

test('the editor fits a phone', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await openEditor(page, { canEdit: true })
  await page.getByRole('button', { name: 'Edit image' }).click()
  const dialog = page.getByRole('dialog', { name: 'Edit beach.jpg' })
  await expect(dialog.getByRole('img', { name: 'beach.jpg' })).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
  for (const name of ['Save', 'Save as copy', 'Undo all']) {
    const box = (await dialog.getByRole('button', { name, exact: true }).boundingBox())!
    expect(box.x + box.width).toBeLessThanOrEqual(390)
  }
})

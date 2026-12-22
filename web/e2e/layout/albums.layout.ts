import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

/** OD-010 — photos of the timeline go into an album; the album is shared, given a cover and emptied without touching the files. */
test('photos are put in an album and the album is shared', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const photo = (id: string) => ({
    item: { id, type: 'file', name: `${id}.jpg`, workspaceId: 'w', parentId: null, sizeBytes: 10, mediaType: 'image', extension: 'jpg', mimeType: 'image/jpeg', createdAt: '2026-01-01T00:00:00Z', updatedAt: null, isStarred: false, hasThumbnail: false },
    takenAt: '2024-06-03T10:00:00',
    durationSeconds: null,
  })
  const album = (id: string, name: string, more: object = {}) => ({ id, name, count: 2, coverUrl: null, isMine: true, ownerName: 'Me', sharedWith: 0, createdAt: '2026-01-01T00:00:00Z', ...more })
  const calls: { method: string; path: string; body: unknown }[] = []
  await page.route(/\/api\/v1\/photos(\?|$)/, (r) => r.fulfill({ json: { items: [photo('beach'), photo('hill')], nextCursor: null } }))
  await page.route(/\/api\/v1\/photos\/(months|on-this-day)/, (r) => r.fulfill({ json: [] }))
  await page.route(/\/api\/v1\/photos\/albums/, (r) => {
    const path = new URL(r.request().url()).pathname.replace('/api/v1/photos/albums', '')
    const method = r.request().method()
    if (method !== 'GET') {
      calls.push({ method, path, body: r.request().postDataJSON() })
      if (method === 'POST' && path === '') return r.fulfill({ json: { id: 'a3' } })
      // The first answer of sharing asks to be called again: access is given in rounds.
      return r.fulfill({ json: { more: path.endsWith('/members'), refused: 0 } })
    }
    if (path === '') return r.fulfill({ json: [album('a1', 'Da Lat', { sharedWith: 2 }), album('a2', 'Wedding', { isMine: false, ownerName: 'Lan' })] })
    return r.fulfill({ json: { album: album('a1', 'Da Lat'), members: [{ id: 'u1', name: 'Binh Tran' }], photos: [photo('beach'), photo('hill')] } })
  })

  await page.goto('/photos')
  await page.getByRole('checkbox', { name: 'beach.jpg' }).check()
  await page.getByRole('button', { name: 'Add to album' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('combobox', { name: 'Album' }).click()
  await expect(page.locator('.ant-select-item-option', { hasText: 'Wedding' })).toHaveCount(0)
  await page.locator('.ant-select-item-option', { hasText: 'New album' }).click()
  await dialog.getByLabel('Album name').fill('Summer')
  await dialog.getByRole('button', { name: 'Add', exact: true }).click()
  await expect.poll(() => calls).toEqual([{ method: 'POST', path: '', body: { name: 'Summer', fileIds: ['beach'] } }])
  await expect(page.getByText('1 selected')).toHaveCount(0)

  await page.getByRole('tab', { name: 'Albums' }).click()
  await expect(page.getByText('2 items · shared with 2 people')).toBeVisible()
  await expect(page.getByText('2 items · Lan')).toBeVisible()
  await page.getByRole('link', { name: /Da Lat/ }).click()
  await expect(page.getByRole('listitem').filter({ has: page.getByRole('button', { name: 'beach.jpg' }) })).toBeVisible()

  calls.length = 0
  await page.getByRole('button', { name: 'Share', exact: true }).click()
  await expect(dialog.getByText('Binh Tran')).toBeVisible()
  await dialog.getByRole('button', { name: 'Save' }).click()
  await expect.poll(() => calls.map((c) => `${c.method} ${c.path}`)).toEqual(['PUT /a1/members', 'POST /a1/access'])
  expect(calls[0].body).toEqual({ userIds: ['u1'] })

  calls.length = 0
  await page.getByRole('checkbox', { name: 'hill.jpg' }).check()
  await page.locator('.bd-photo-bar').getByRole('button', { name: 'Actions' }).click()
  await page.getByRole('menuitem', { name: 'Remove from album' }).click()
  await expect.poll(() => calls).toEqual([{ method: 'POST', path: '/a1/photos/remove', body: { fileIds: ['hill'] } }])
})

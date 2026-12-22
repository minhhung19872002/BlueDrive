import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

const pad = (n: number) => String(n).padStart(2, '0')

/** OD-009, OD-011 — photos under the day they were taken, more on demand, a month to jump to, and this day in earlier years. */
test('photos stand under their day and a month can be picked', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const photo = (id: string, takenAt: string, mediaType = 'image') => ({
    item: { id, type: 'file', name: `${id}.jpg`, workspaceId: 'w', parentId: null, sizeBytes: 10, mediaType, extension: 'jpg', mimeType: 'image/jpeg', createdAt: '2026-01-01T00:00:00Z', updatedAt: null, isStarred: false, hasThumbnail: false },
    takenAt,
    durationSeconds: mediaType === 'video' ? 75 : null,
  })
  const now = new Date()
  const asked: (string | null)[] = []
  await page.route(/\/api\/v1\/photos(\?|$)/, (r) => {
    const q = new URL(r.request().url()).searchParams
    asked.push(q.get('month'))
    if (q.get('month')) return r.fulfill({ json: { items: [photo('may', '2024-05-02T10:00:00')], nextCursor: null } })
    return r.fulfill({
      json: q.get('cursor')
        ? { items: [photo('lake', '2024-06-01T08:00:00')], nextCursor: null }
        : { items: [photo('beach', '2024-06-03T10:00:00'), photo('clip', '2024-06-03T09:00:00', 'video'), photo('hill', '2024-06-01T10:00:00')], nextCursor: 'next' },
    })
  })
  await page.route(/\/api\/v1\/photos\/months/, (r) => r.fulfill({ json: [{ year: 2024, month: 6, count: 4 }, { year: 2024, month: 5, count: 1 }] }))
  await page.route(/\/api\/v1\/photos\/on-this-day/, (r) =>
    r.fulfill({ json: [photo('memory', `${now.getFullYear() - 2}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}T10:00:00`)] }))
  await page.setViewportSize({ width: 1366, height: 900 })
  await page.goto('/photos')
  await expect(page.getByRole('region', { name: 'On this day' }).getByText('2 years ago')).toBeVisible()
  await expect(page.getByRole('region', { name: 'June 3, 2024' }).getByRole('listitem')).toHaveCount(2)
  await expect(page.getByText('1:15')).toBeVisible()
  const first = page.getByRole('region', { name: 'June 1, 2024' }).getByRole('listitem')
  await expect(first).toHaveCount(1)
  await page.getByRole('button', { name: 'Show more' }).click()
  await expect(first).toHaveCount(2)
  await expect(page.getByRole('button', { name: 'Show more' })).toHaveCount(0)

  await page.getByRole('checkbox', { name: 'beach.jpg' }).check()
  await page.getByRole('checkbox', { name: 'hill.jpg' }).check()
  await expect(page.getByText('2 selected')).toBeVisible()

  await page.getByRole('combobox', { name: 'Go to month' }).click()
  await page.locator('.ant-select-item-option', { hasText: 'May 2024 (1)' }).click()
  await expect(page.getByRole('region', { name: 'May 2, 2024' })).toBeVisible()
  await expect(page.getByRole('region', { name: 'June 3, 2024' })).toHaveCount(0)
  await expect(page.getByText('2 selected')).toHaveCount(0)
  expect(asked.at(-1)).toBe('2024-05')
})

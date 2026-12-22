import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

const answer = (kind: string, title: string, more: object) => ({ id: title, kind, title, url: '', keywords: [], audiences: [], ...more })

/** SP-256 — questions and acronyms are kept beside the bookmarks and answer above the results, also when nothing else is found. */
test('questions and acronyms answer above the results', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const all = [
    answer('bookmark', 'Leave policy', { url: 'https://example.org/leave', keywords: ['leave'] }),
    answer('qna', 'How do I reset my password?', { description: 'Open your account page.', url: 'https://example.org/help' }),
    answer('acronym', 'SLA', { standsFor: 'Service level agreement' }),
  ]
  const saved: Record<string, unknown>[] = []
  await page.route(/\/api\/v1\/search\/bookmarks$/, (r) => {
    if (r.request().method() === 'GET') return r.fulfill({ json: all })
    saved.push(r.request().postDataJSON() as Record<string, unknown>)
    return r.fulfill({ json: { id: 'new' } })
  })
  await page.route(/\/api\/v1\/search\/all$/, (r) => r.fulfill({ json: { results: [], total: 0, bookmarks: all, refiners: {}, verticals: [], page: 1, pageSize: 20 } }))
  await page.goto('/sites/admin/search')
  await expect(page.getByRole('button', { name: 'Leave policy' })).toBeVisible()
  await page.getByRole('tab', { name: 'Acronyms' }).click()
  await expect(page.getByRole('button', { name: 'Leave policy' })).toHaveCount(0)
  await expect(page.getByText('Service level agreement')).toBeVisible()
  await page.getByRole('button', { name: 'Add an acronym' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByLabel('Acronym', { exact: true }).fill('KPI')
  await expect(dialog.getByRole('button', { name: 'OK' })).toBeDisabled()
  await dialog.getByLabel('Stands for').fill('Key performance indicator')
  await dialog.getByRole('button', { name: 'OK' }).click()
  await expect.poll(() => saved.length).toBe(1)
  expect(saved[0]).toMatchObject({ kind: 'acronym', title: 'KPI', standsFor: 'Key performance indicator', url: '' })

  await page.goto('/sites/search?q=sla')
  await expect(page.getByText('SLA: Service level agreement')).toBeVisible()
  await expect(page.getByText('Open your account page.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Learn more' })).toHaveAttribute('href', 'https://example.org/help')
  await expect(page.getByRole('link', { name: 'Leave policy' })).toBeVisible()
})

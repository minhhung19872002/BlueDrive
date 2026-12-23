import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

const message = (over: object) => ({ id: 'm1', title: 'New leave form', body: 'Line one\n<b>not bold</b>', buttonText: 'Open the form', buttonUrl: 'https://hr.acme.test/leave', urgent: false, endAt: null, ...over })

/** P-DRIVE-16 — the organization's messages: text only, counted when seen, gone once closed or past their time. */
test('a message of the organization is shown, counted and closed for good', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const events: string[] = []
  await page.route(/\/api\/v1\/launcher\/messages$/, (r) =>
    r.fulfill({ json: { items: [message({ id: 'm2', title: 'Office closed tomorrow', body: null, buttonText: null, buttonUrl: null, urgent: true }), message({})] } }))
  await page.route(/\/api\/v1\/launcher\/messages\/[^/]+\/events$/, (r) => {
    events.push(`${r.request().url().split('/').at(-2)} ${(r.request().postDataJSON() as { event: string }).event}`)
    return r.fulfill({ status: 204 })
  })
  await page.goto('/')
  const region = page.getByRole('region', { name: 'Messages from your organization' })
  await expect(region.getByText('Office closed tomorrow')).toBeVisible()
  await expect(region.getByText('<b>not bold</b>')).toBeVisible()
  const button = region.getByRole('link', { name: 'Open the form' })
  await expect(button).toHaveAttribute('href', 'https://hr.acme.test/leave')
  await expect(button).toHaveAttribute('rel', /noopener/)
  await expect.poll(() => [...events].sort()).toEqual(['m1 SHOWN', 'm2 SHOWN'])

  // Another screen of the same visit does not count again.
  await page.getByRole('menuitem', { name: 'Shared' }).first().click()
  await expect(page).toHaveURL(/\/shared/)
  await region.getByRole('button', { name: 'Close: New leave form' }).click()
  await expect(region.getByText('New leave form')).toHaveCount(0)
  await expect.poll(() => events.slice(2)).toEqual(['m1 DISMISSED'])

  // Closed stays closed although the server still answers with it.
  await page.reload()
  await expect(region.getByText('Office closed tomorrow')).toBeVisible()
  await expect(region.getByText('New leave form')).toHaveCount(0)
})

test('a message leaves the screen when its time is over', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const end = Date.now() + 8000
  await page.route(/\/api\/v1\/launcher\/messages$/, (r) => r.fulfill({ json: { items: Date.now() < end ? [message({ endAt: new Date(end).toISOString() })] : [] } }))
  await page.route(/\/api\/v1\/launcher\/messages\/[^/]+\/events$/, (r) => r.fulfill({ status: 204 }))
  await page.setViewportSize({ width: 375, height: 700 })
  await page.goto('/')
  await expect(page.getByText('New leave form')).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
  await expect(page.getByText('New leave form')).toHaveCount(0, { timeout: 15_000 })
})

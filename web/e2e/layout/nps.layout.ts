import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

/** P-DRIVE-25 — the recommendation survey: a minute after arriving, once a day at most, answered in the corner without covering the work. */
for (const [name, viewport] of Object.entries({ phone: { width: 360, height: 640 }, desktop: { width: 1280, height: 800 } }))
  test(`the survey card is asked for once and sends the answer (${name})`, async ({ page }) => {
    await page.setViewportSize(viewport)
    await page.clock.install()
    await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
    await mockApi(page)
    let asked = 0
    const answers: unknown[] = []
    await page.route(/\/api\/v1\/feedback\/nps\/ask$/, (r) => (asked++, r.fulfill({ json: { ask: true } })))
    await page.route(/\/api\/v1\/feedback\/nps$/, (r) => (answers.push(r.request().postDataJSON()), r.fulfill({ status: 204 })))
    await page.goto('/trash')
    const card = page.getByRole('region', { name: 'Survey about BlueDrive' })
    await expect(page.getByRole('banner')).toBeVisible()
    await page.clock.runFor(50_000)
    expect(asked).toBe(0)
    await page.clock.runFor(15_000)
    await expect(card).toBeVisible()
    await expect(card.getByRole('button', { name: 'Send' })).toHaveCount(0)

    const scores = card.locator('.ant-radio-button-wrapper')
    await expect(scores).toHaveCount(11)
    await scores.filter({ hasText: /^8$/ }).click()
    const box = (await card.boundingBox())!
    expect(box.x).toBeGreaterThanOrEqual(0)
    expect(box.x + box.width).toBeLessThanOrEqual(viewport.width)
    expect(box.y).toBeGreaterThanOrEqual(0)
    expect(await card.evaluate((e) => e.scrollWidth <= e.clientWidth)).toBe(true)
    await card.getByRole('textbox', { name: /main reason/ }).fill('  Fast search ')
    await card.getByRole('button', { name: 'Send' }).click()
    await expect(card).toHaveCount(0)
    expect(answers).toEqual([{ score: 8, area: null, comment: 'Fast search' }])

    // The same day nothing asks again.
    await page.reload()
    await expect(page.getByRole('banner')).toBeVisible()
    await page.clock.runFor(130_000)
    expect(asked).toBe(1)
  })

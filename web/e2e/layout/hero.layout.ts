import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

const G = '44444444-4444-4444-8444-444444444444'
const tile = (title: string) => ({ title, description: 'Who does what, by when.', link: `/sites/alpha/lists/${G}` })
const wp = (id: string, type: string, props: Record<string, unknown>) => ({ id, type, props })

/** SP-017 — a home page from a site template: the first tile of the hero is the large one also when the tiles are links. */
for (const [name, width] of [['desktop', 1440], ['phone', 390]] as const)
  test(`the hero of a template's home page fills its space on a ${name}`, async ({ page }) => {
    await page.setViewportSize({ width, height: 1000 })
    await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
    await mockApi(page)
    const content = {
      schemaVersion: 1,
      sections: [
        { id: 's1', layout: 'one', columns: [{ webParts: [wp('hero', 'hero', { layout: 'tiles', items: [tile('Project charter'), tile('Project tracker'), tile('Issue tracker')] })] }] },
        {
          id: 's2', layout: 'oneThirdRight',
          columns: [
            { webParts: [wp('news', 'news', { source: 'site', layout: 'topStory', count: 4, title: 'Project news' }), wp('call', 'callToAction', { text: 'Something is not working?', buttonLabel: 'Open a ticket', url: '/', background: 'soft', alignment: 'center' })] },
            { webParts: [wp('count', 'countdown', { target: '2027-03-01T00:00:00Z', title: 'Next milestone' }), wp('people', 'people', { userIds: [G], layout: 'descriptive', title: 'Project leads' }), wp('links', 'quickLinks', { layout: 'list', title: 'Quick links', items: [{ title: 'Documents', url: '/' }] })] },
          ],
        },
      ],
    }
    await page.route(/\/api\/v1\/pages\/[^/]+\/live$/, (r) => r.fulfill({ json: { epoch: 1, updates: [], content, title: 'Project' } }))
    await page.goto('/sites/alpha/pages/33333333-3333-4333-8333-333333333333?edit=1')
    const tiles = page.locator('.bs-hero-tiles > *')
    await expect(tiles).toHaveCount(3, { timeout: 30_000 })
    const [first, second, third] = [(await tiles.nth(0).boundingBox())!, (await tiles.nth(1).boundingBox())!, (await tiles.nth(2).boundingBox())!]
    const grid = (await page.locator('.bs-hero-tiles').boundingBox())!
    if (process.env.HERO_SHOT) await page.screenshot({ path: `${process.env.HERO_SHOT}/hero-${name}.png`, fullPage: true })
    if (name === 'desktop') {
      expect(first.height).toBeGreaterThan(second.height * 1.8)
      expect(third.y).toBeGreaterThan(second.y + second.height - 1)
      for (const t of [second, third]) expect(Math.abs(t.x + t.width - grid.x - grid.width)).toBeLessThan(2)
    } else {
      expect(Math.abs(first.height - second.height)).toBeLessThan(2)
      expect(second.y).toBeGreaterThan(first.y + first.height - 1)
    }
    expect(Math.abs((await tiles.nth(0).locator('.bs-hero-tile').boundingBox())!.height - first.height)).toBeLessThan(2)
  })

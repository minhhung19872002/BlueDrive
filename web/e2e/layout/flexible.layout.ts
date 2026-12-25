import { expect, test, type Page } from '@playwright/test'
import { mockApi } from './mockApi'

type Box = { x: number; y: number; w: number; h: number }
type Part = { id: string; type: string; props: { html: string }; grid?: Box }
const part = (id: string, grid?: Box): Part => ({ id, type: 'text', props: { html: `<p>${id}</p>` }, grid })

/** Opens the page editor on `sections`; `saved()` is the content of the last auto-save. */
async function openEditor(page: Page, sections: unknown[]) {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const content = { schemaVersion: 1, sections }
  let last: { sections: { layout: string; columns: { webParts: Part[] }[] }[] } | undefined
  await page.route(/\/api\/v1\/pages\/[^/]+\/live$/, (r) => r.fulfill({ json: { epoch: 1, updates: [], content, title: 'Flexible page' } }))
  await page.route(/\/api\/v1\/pages\/[^/]+\/live\/updates/, (r) => r.fulfill({ json: r.request().method() === 'GET' ? [] : { seq: 1, compact: false } }))
  await page.route(/\/api\/v1\/pages\/[^/]+\/content$/, (r) => {
    last = r.request().postDataJSON().content
    return r.fulfill({ json: last })
  })
  await page.goto('/sites/alpha/pages/33333333-3333-4333-8333-333333333333?edit=1')
  await expect(page.locator('.bs-editor')).toBeVisible({ timeout: 30_000 })
  const places = () => Object.fromEntries((last?.sections[0]?.columns[0]?.webParts ?? []).map((w) => [w.id, w.grid && `${w.grid.x},${w.grid.y} ${w.grid.w}x${w.grid.h}`]))
  return { places, layout: () => last?.sections[0]?.layout, saved: () => last }
}

const box = (page: Page, id: string) => page.locator(`.bs-flex-item:has([data-wp-id="${id}"])`)

async function drag(page: Page, id: string, handle: string, dx: number, dy: number) {
  await box(page, id).hover()
  const at = (await box(page, id).locator(handle).boundingBox())!
  await page.mouse.move(at.x + at.width / 2, at.y + at.height / 2)
  await page.mouse.down()
  await page.mouse.move(at.x + at.width / 2 + dx, at.y + at.height / 2 + dy, { steps: 8 })
  await page.mouse.up()
}

/** SP-065 — web parts stand anywhere in a flexible section. */
test('web parts are dragged and resized in a flexible section', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 1000 })
  const editor = await openEditor(page, [
    { id: 's1', layout: 'flexible', columns: [{ webParts: [part('alpha', { x: 0, y: 0, w: 6, h: 6 }), part('beta', { x: 6, y: 0, w: 6, h: 6 })] }] },
  ])
  const width = (await page.locator('.bs-flex-grid').boundingBox())!.width
  const cell = (width + 16) / 12
  const [a, b] = [(await box(page, 'alpha').boundingBox())!, (await box(page, 'beta').boundingBox())!]
  expect(Math.abs(a.y - b.y)).toBeLessThan(2)
  expect(b.x - a.x).toBeCloseTo(cell * 6, 0)

  // Four columns to the right: beta is in the way and goes below.
  await drag(page, 'alpha', '.bs-flex-grip', cell * 4, 0)
  await expect.poll(editor.places, { timeout: 15_000 }).toEqual({ alpha: '4,0 6x6', beta: '6,6 6x6' })
  // Smaller by its corner; nothing moves back by itself.
  await drag(page, 'alpha', '.bs-flex-corner', -cell * 2, 64)
  await expect.poll(editor.places, { timeout: 15_000 }).toEqual({ alpha: '4,0 4x8', beta: '6,8 6x6' })
  // Undo takes one drag back as a whole.
  await page.getByRole('button', { name: 'Undo' }).click()
  await expect.poll(editor.places, { timeout: 15_000 }).not.toEqual({ alpha: '4,0 4x8', beta: '6,8 6x6' })
})

test('a flexible section works with the keyboard and with the fields of the pane', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 1000 })
  const editor = await openEditor(page, [
    { id: 's1', layout: 'two', columns: [{ webParts: [part('alpha')] }, { webParts: [part('beta')] }] },
  ])
  // Two columns become flexible with everything where it was.
  // (On a slow machine a click on the option while the list is still opening chooses nothing.)
  await expect(async () => {
    await page.getByRole('combobox', { name: 'Section layout' }).click()
    await page.locator('.ant-select-item-option', { hasText: 'Flexible' }).click({ timeout: 2_000 })
    await expect(page.locator('.ant-select', { has: page.getByRole('combobox', { name: 'Section layout' }) })).toContainText('Flexible', { timeout: 2_000 })
  }).toPass({ timeout: 20_000 })
  await expect.poll(editor.places, { timeout: 15_000 }).toEqual({ alpha: '0,0 6x6', beta: '6,0 6x6' })

  await page.locator('[data-wp-id="alpha"]').focus()
  await page.keyboard.press('Alt+ArrowDown')
  await page.keyboard.press('Alt+Shift+ArrowLeft')
  await expect.poll(editor.places, { timeout: 15_000 }).toEqual({ alpha: '0,1 5x6', beta: '6,0 6x6' })
  // Two keys before the screen has followed the first: neither is lost.
  await page.locator('[data-wp-id="alpha"]').evaluate((el) => {
    const press = (key: string, shiftKey: boolean) => el.dispatchEvent(new KeyboardEvent('keydown', { key, altKey: true, shiftKey, bubbles: true, cancelable: true }))
    press('ArrowUp', false)
    press('ArrowRight', true)
    press('ArrowDown', false)
    press('ArrowLeft', true)
    press('ArrowLeft', true)
  })
  await expect.poll(editor.places, { timeout: 15_000 }).toEqual({ alpha: '0,1 4x6', beta: '6,0 6x6' })
  await page.locator('[data-wp-id="alpha"]').press('Alt+Shift+ArrowRight')
  await expect.poll(editor.places, { timeout: 15_000 }).toEqual({ alpha: '0,1 5x6', beta: '6,0 6x6' })
  const pane = page.locator('.bs-pane')
  await pane.getByLabel('Column (1–12)').fill('7')
  await pane.getByLabel('Column (1–12)').press('Tab')
  await expect.poll(editor.places, { timeout: 15_000 }).toEqual({ alpha: '6,1 5x6', beta: '6,7 6x6' })

  // Back to one column: reading order, no places left.
  await page.getByRole('combobox', { name: 'Section layout' }).click()
  await page.locator('.ant-select-item-option', { hasText: 'One column' }).click()
  await expect.poll(editor.layout, { timeout: 15_000 }).toBe('one')
  expect(editor.saved()!.sections[0]!.columns[0]!.webParts.map((w) => [w.id, w.grid])).toEqual([['alpha', undefined], ['beta', undefined]])
})

test('readers see the places; tall content pushes the rest down; phones get one column', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 1000 })
  const tall = { ...part('tall', { x: 0, y: 0, w: 4, h: 2 }), props: { html: '<p>line</p>'.repeat(30) } }
  await openEditor(page, [{ id: 's1', layout: 'flexible', columns: [{ webParts: [part('below', { x: 0, y: 2, w: 12, h: 2 }), tall, part('right', { x: 8, y: 0, w: 4, h: 2 })] }] }])
  await page.getByRole('button', { name: 'Desktop preview' }).click()
  const items = page.locator('.ant-modal .bs-flex-item')
  await expect(items).toHaveText([/line/, 'right', 'below'])
  // The dialog opens with a zoom: measured again until it stands still.
  await expect(async () => {
    const [t, r, b] = await Promise.all([0, 1, 2].map(async (i) => (await items.nth(i).boundingBox())!))
    expect(t!.height).toBeGreaterThan(600)
    expect(r!.x).toBeGreaterThan(t!.x + t!.width)
    expect(b!.y).toBeGreaterThanOrEqual(t!.y + t!.height)
    expect(b!.width).toBeGreaterThan(t!.width * 2.5)
  }).toPass({ timeout: 15_000 })
  await page.locator('.ant-modal-close').click()
  await page.getByRole('button', { name: 'Mobile preview' }).click()
  const phone = page.locator('.bs-preview-mobile .bs-flex-item')
  await expect(phone).toHaveCount(3)
  await expect(async () => {
    const xs = await Promise.all([0, 1, 2].map(async (i) => (await phone.nth(i).boundingBox())!.x))
    expect(new Set(xs.map(Math.round)).size).toBe(1)
  }).toPass({ timeout: 15_000 })
})

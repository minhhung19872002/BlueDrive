import { expect, test, type Page } from '@playwright/test'
import { me, mockApi } from './mockApi'

/** OD-106 — "Sync": hands the folder to the desktop app, only where the server offers an app that understands it. */
async function open(page: Page, version: string | null, user: object = me) {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  await page.route(/\/api\/v1\/auth\/me$/, (r) => r.fulfill({ json: user }))
  await page.route('**/downloads/desktop/releases.json', (r) =>
    version ? r.fulfill({ json: { product: 'BlueDrive Desktop', channels: { beta: { version } } } }) : r.fulfill({ status: 404, body: '' }))
  const releases = page.waitForResponse('**/downloads/desktop/releases.json', { timeout: 5000 }).catch(() => null)
  await page.goto('/my-drive?folder=01999999-0000-7000-8000-000000000001')
  await expect(page.getByRole('button', { name: 'Notify me' })).toBeVisible()
  await releases
}

const sync = (page: Page) => page.getByRole('button', { name: 'Sync', exact: true })

test('the folder on screen is handed to the desktop app', async ({ page }) => {
  await open(page, '1.0.0-beta.5')
  const asked = page.context().newCDPSession(page).then(async (cdp) => {
    await cdp.send('Page.enable')
    return new Promise<string>((done) => cdp.on('Page.frameRequestedNavigation', (e) => done(e.url)))
  })
  await expect(sync(page)).toBeVisible()
  await page.waitForTimeout(200) // the CDP session listens
  await sync(page).click()
  expect(await asked).toMatch(/^bluedrive-desktop:\/\/sync\/[^/]+\/01999999-0000-7000-8000-000000000001$/)
  await expect(page.getByText('install or update it from your account menu › Get the desktop app', { exact: false })).toBeVisible()
})

test('no button when the app offered is too old, absent, or the device may not sync', async ({ page }) => {
  await open(page, '1.0.0-beta.4')
  await expect(sync(page)).toHaveCount(0)
  await page.unrouteAll()
  await open(page, null)
  await expect(sync(page)).toHaveCount(0)
  await page.unrouteAll()
  await open(page, '1.0.0-beta.5', { ...me, webOnlyDevice: true })
  await expect(sync(page)).toHaveCount(0)
})

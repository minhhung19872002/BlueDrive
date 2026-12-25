import { request as httpsRequest } from 'node:https'
import { chromium, expect, test, type Browser, type Page } from '@playwright/test'
import { BLUEID_HOST, CSRF, atBlueId, signInAtBlueId } from './blueid'

/**
 * BlueSite at each organisation's own address, through a real BlueID and the real web server configuration (deploy/nginx.conf): content
 * security policies, cookies and redirects between addresses only show their effect in a browser.
 *   E2E_BLUESITE_DOMAIN  the common address without https:// (dev: bluesite.blue.test, registered at BlueID dev), served with TLS
 *   E2E_BLUESITE_OTHER  the short name of the second organisation, default beta-mail
 *   E2E_BLUESITE_TLS     where that TLS listens, default 127.0.0.1:5443
 * docs/chuyen-sang-blueid.md "Chạy dev với BlueID" says how to run it.
 */
const ROOT = process.env.E2E_BLUESITE_DOMAIN ?? ''
const TLS = process.env.E2E_BLUESITE_TLS ?? '127.0.0.1:5443'
const ACME = `https://acme.${ROOT}`
const OTHER = `https://${process.env.E2E_BLUESITE_OTHER ?? 'beta-mail'}.${ROOT}`
const OTHER_PERSON = process.env.E2E_BLUEID_OTHER_TENANT ?? 'dmitri.garcia@bluemail.test'
const PERSON = 'ana.nguyen@acme.test'

test.skip(!ROOT, 'E2E_BLUESITE_DOMAIN is not set')

let browser: Browser
test.beforeAll(async () => {
  browser = await chromium.launch({ args: [`--host-resolver-rules=MAP ${ROOT}:443 ${TLS},MAP *.${ROOT}:443 ${TLS},MAP ${BLUEID_HOST} 127.0.0.1`] })
})
test.afterAll(() => browser?.close())

/** A browser of its own; collects what the page's content security policy stopped. */
async function visitor() {
  const context = await browser.newContext({ ignoreHTTPSErrors: true, locale: 'en-GB', storageState: { cookies: [], origins: [] } })
  await context.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  const page = await context.newPage()
  const blocked: string[] = []
  page.on('console', (m) => {
    if (/content security policy/i.test(m.text())) blocked.push(m.text())
  })
  return { context, page, blocked }
}
const status = (page: Page, path: string) => page.evaluate(async (p) => (await fetch(p)).status, path)

/** A call outside any browser: the names exist only in the browser's own resolver. */
function call(url: string, { method = 'GET', cookie = '' } = {}): Promise<number> {
  const { host, pathname, search } = new URL(url)
  const [address, port] = TLS.split(':')
  return new Promise((resolve, reject) => {
    httpsRequest(
      { host: address, port, servername: host, rejectUnauthorized: false, method, path: pathname + search, headers: { ...CSRF, host, cookie } },
      (r) => resolve((r.resume(), r.statusCode ?? 0)),
    ).on('error', reject).end()
  })
}

test('a person signs in at their organisation’s address, works there and signs out', async () => {
  const { context, page, blocked } = await visitor()
  await page.goto(`${ACME}/sites/requests`)
  await signInAtBlueId(page, PERSON)
  await page.waitForURL(`${ACME}/sites/requests`)
  await expect(page.locator('.bs-app-header')).toBeVisible()
  await expect(page).toHaveTitle(/BlueSite/)

  const session = (await context.cookies()).filter((c) => c.name.startsWith('__Host-bd_session'))
  expect(new Set(session.map((c) => c.domain))).toEqual(new Set([`acme.${ROOT}`]))
  expect((await context.cookies()).filter((c) => c.domain === ROOT && c.name.includes('session'))).toEqual([])

  // The realtime channel opens at this address (its Origin is checked).
  const socket = page.waitForEvent('websocket', { predicate: (w) => w.url().startsWith(`wss://acme.${ROOT}/hubs/`) })
  await page.goto(`${ACME}/`)
  await (await socket).waitForEvent('framereceived')

  // At another organisation's address: BlueID knows the person, that organisation does not.
  await page.goto(`${OTHER}/sites/requests`)
  await page.waitForURL(new RegExp(`^${OTHER}/login\\?error=wrong_tenant`))
  expect(await status(page, '/api/v1/auth/me')).toBe(401)

  // The common address leads home.
  await page.goto(`https://${ROOT}/lists`)
  await page.waitForURL(`${ACME}/lists`)
  await expect(page.locator('.bs-app-header')).toBeVisible()

  await page.waitForLoadState('networkidle')
  await page.evaluate(() => window.location.assign('/api/v1/auth/signout'))
  // Back at the organisation's address without a session, and BlueID asks who it is: its session ended too.
  await page.waitForURL((url) => atBlueId(url) && url.pathname.startsWith('/login'))
  await page.goto(`${ACME}/login?error=signin_failed`)
  expect(await status(page, '/api/v1/auth/me')).toBe(401)
  expect(blocked).toEqual([])
  await context.close()
})

test('a session of one organisation opens nothing at another’s address', async () => {
  const acme = await visitor()
  await acme.page.goto(ACME)
  await signInAtBlueId(acme.page, PERSON)
  await acme.page.waitForURL(`${ACME}/`)
  const other = await visitor()
  await other.page.goto(OTHER)
  await signInAtBlueId(other.page, OTHER_PERSON)
  await other.page.waitForURL(`${OTHER}/`)

  // Their cookie carried by hand to the other organisation's address.
  const stolen = (await acme.context.cookies(ACME)).filter((c) => c.name.startsWith('__Host-bd_session')).map((c) => `${c.name}=${c.value}`).join('; ')
  for (const [path, method] of [['/api/v1/auth/me', 'GET'], ['/api/v1/sites', 'GET'], ['/hubs/notifications/negotiate?negotiateVersion=1', 'POST']])
    expect(await call(`${OTHER}${path}`, { method, cookie: stolen }), path).toBe(403)
  expect(await call(`${ACME}/api/v1/auth/me`, { cookie: stolen }), 'the cookie itself is good').toBe(200)
  await Promise.all([acme, other].map((v) => v.context.close()))
})

test('a name nobody has', async () => {
  const { context, page } = await visitor()
  await page.goto(`https://nobody-here.${ROOT}/sites/news`)
  await expect(page.locator('.ant-result-404')).toBeVisible()
  expect(await status(page, '/api/v1/auth/branding')).toBe(404)
  expect(await call(`${ACME}/internal/site-domain?domain=acme.${ROOT}`), 'not for the public').toBe(404)
  await context.close()
})

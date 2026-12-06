import { createHash, randomBytes } from 'node:crypto'
import { createServer } from 'node:http'
import { request as httpsRequest } from 'node:https'
import type { AddressInfo } from 'node:net'
import { HubConnectionBuilder, HubConnectionState, HttpTransportType, LogLevel, type HubConnection } from '@microsoft/signalr'
import { expect, request, test, type APIRequestContext, type Browser } from '@playwright/test'
import { ADMIN, BLUEID_HOST, MEMBERS, atBlueId, signIn, signInAtBlueId } from './blueid'

/**
 * Revocation at BlueID reaches every way in within 5 seconds (docs/chuyen-sang-blueid.md, steps B2 and B4; BlueID contract 7.5):
 * a person signed in on the web and on BlueDrive Desktop is disabled in BlueID's admin portal; BlueID sends user.disabled to
 * /blueid/events and BlueDrive then refuses the web session and the desktop's access token and closes their SignalR connections.
 *
 * The desktop part follows BlueDrive Desktop's own sign-in (desktop/src/BlueDrive.Sync.Client/Auth.cs): the server's sign-in page sends
 * the browser to BlueID as the desktop's public client (PKCE, loopback redirect), the code is exchanged at BlueID's token endpoint, and
 * the installation enrols at BlueDrive.
 *
 * Needs BlueID's events to reach this BlueDrive (product-clients.json: eventEndpoint = E2E_BASE_URL/blueid/events) and a member who is
 * not used by a test running at the same time: E2E_BLUEID_REVOKE_USER, default the third of E2E_BLUEID_MEMBERS.
 */
const PERSON = process.env.E2E_BLUEID_REVOKE_USER ?? MEMBERS[2]
const BLUEID_PORT = process.env.E2E_BLUEID_PORT ?? '54443'
const BLUEID = `https://${BLUEID_HOST}:${BLUEID_PORT}`
const WITHIN_MS = 5_000

test.use({ storageState: { cookies: [], origins: [] } })

/** DNS lookup that answers 127.0.0.1 (Node asks for one address or, with `all`, for a list). */
// eslint-disable-next-line @typescript-eslint/no-explicit-any
function toThisMachine(_host: string, options: { all?: boolean }, cb: (...args: any[]) => void) {
  if (options?.all) cb(null, [{ address: '127.0.0.1', family: 4 }])
  else cb(null, '127.0.0.1', 4)
}

/** A call to BlueID from Node: id.blue.test is mapped to this machine as in the browser, its certificate is BlueID dev's own CA. */
function blueIdCall(path: string, form?: Record<string, string>): Promise<{ status: number; json: Record<string, unknown> }> {
  const body = form ? new URLSearchParams(form).toString() : undefined
  const devHost = BLUEID_HOST === 'id.blue.test'
  return new Promise((resolve, reject) => {
    const req = httpsRequest(
      new URL(path, BLUEID),
      {
        method: form ? 'POST' : 'GET',
        headers: form ? { 'Content-Type': 'application/x-www-form-urlencoded', 'Content-Length': Buffer.byteLength(body!) } : {},
        rejectUnauthorized: !devHost,
        ...(devHost ? { lookup: toThisMachine } : {}),
      },
      (res) => {
        let text = ''
        res.on('data', (c) => (text += c))
        res.on('end', () => resolve({ status: res.statusCode ?? 0, json: text ? JSON.parse(text) : {} }))
      },
    )
    req.on('error', reject)
    req.end(body)
  })
}

/** BlueDrive Desktop's sign-in, as the app does it: returns its BlueID access token and the enrolled device. */
async function desktopSignIn(browser: Browser, baseURL: string, email: string) {
  const config = await (await fetch(`${baseURL}/api/v1/auth/desktop`)).json()
  const discovery = (await blueIdCall('/.well-known/openid-configuration')).json
  const verifier = randomBytes(48).toString('base64url')
  const challenge = createHash('sha256').update(verifier).digest('base64url')
  const state = randomBytes(16).toString('base64url')

  // The loopback listener of the app (any free port on 127.0.0.1): answers the callback and keeps its query.
  let callback: URL | undefined
  const listener = createServer((req, res) => {
    const url = new URL(req.url ?? '/', 'http://127.0.0.1')
    if (url.pathname === '/oauth/callback') callback = url
    res.writeHead(url.pathname === '/oauth/callback' ? 200 : 404, { 'Content-Type': 'text/html; charset=utf-8' })
    res.end('Đã đăng nhập BlueDrive Desktop.')
  })
  await new Promise<void>((resolve) => listener.listen(0, '127.0.0.1', resolve))
  const redirect = `http://127.0.0.1:${(listener.address() as AddressInfo).port}/oauth/callback`

  const context = await browser.newContext({ ignoreHTTPSErrors: true })
  try {
    const page = await context.newPage()
    await page.goto(
      `${baseURL}/connect/authorize?client_id=bluedrive-desktop&redirect_uri=${encodeURIComponent(redirect)}&code_challenge=${challenge}` +
        `&code_challenge_method=S256&state=${state}&device_name=E2E-PC`,
    )
    await signInAtBlueId(page, email)
    await expect.poll(() => callback, { timeout: 30_000 }).toBeTruthy()
    expect(callback!.searchParams.get('state')).toBe(state)

    const tokens = await blueIdCall(discovery.token_endpoint as string, {
      grant_type: 'authorization_code', code: callback!.searchParams.get('code')!, code_verifier: verifier, redirect_uri: redirect,
      client_id: config.clientId, resource: config.resource,
    })
    expect(tokens.status, JSON.stringify(tokens.json)).toBe(200)
    const accessToken = tokens.json.access_token as string

    const enrol = await fetch(`${baseURL}/api/v1/sync/devices/enroll`, {
      method: 'POST',
      headers: { Authorization: `Bearer ${accessToken}`, 'Content-Type': 'application/json' },
      body: JSON.stringify({ name: 'E2E-PC', os: 'Windows 11', appVersion: '2.0.0', machineId: `e2e-${randomBytes(6).toString('hex')}` }),
    })
    expect(enrol.status, await enrol.clone().text()).toBe(200)
    const { deviceId } = await enrol.json()
    return { accessToken, deviceId: deviceId as string }
  } finally {
    await context.close()
    listener.close()
  }
}

/** A SignalR connection the way the clients open it; resolves when it closes. */
async function connect(url: string, options: { accessToken?: string; cookie?: string }): Promise<{ hub: HubConnection; closed: Promise<number> }> {
  const hub = new HubConnectionBuilder()
    .withUrl(url, {
      transport: HttpTransportType.WebSockets,
      skipNegotiation: false,
      ...(options.accessToken ? { accessTokenFactory: () => options.accessToken! } : {}),
      ...(options.cookie ? { headers: { Cookie: options.cookie, 'X-BlueDrive-Csrf': '1' } } : {}),
    })
    .configureLogging(LogLevel.None)
    .build()
  const closed = new Promise<number>((resolve) => hub.onclose(() => resolve(Date.now())))
  await hub.start()
  expect(hub.state).toBe(HubConnectionState.Connected)
  return { hub, closed }
}

/** BlueID's admin portal as the tenant's administrator (cookie session + the portal's CSRF header). */
async function blueIdPortal(browser: Browser): Promise<APIRequestContext> {
  const context = await browser.newContext({ ignoreHTTPSErrors: true })
  const page = await context.newPage()
  await page.goto(`${BLUEID}/portal/`)
  await page.waitForURL((url) => atBlueId(url) && url.pathname.startsWith('/login'), { timeout: 30_000 })
  await page.fill('input[name=UserName]', ADMIN)
  await page.getByRole('button', { name: /next|tiếp/i }).click()
  await page.locator('input[type=password]').fill(process.env.E2E_BLUEID_PASSWORD ?? '')
  await page.locator('button[type=submit]').first().click()
  await page.waitForURL((url) => url.pathname.startsWith('/portal'), { timeout: 30_000 })
  const api = await request.newContext({
    baseURL: BLUEID, storageState: await context.storageState(), extraHTTPHeaders: { 'X-BlueID-CSRF': '1', Accept: 'application/json' },
    ignoreHTTPSErrors: true,
  })
  await context.close()
  return api
}

/** Waits until check() holds; returns when it first did (ms since epoch). */
async function firstTime(check: () => Promise<boolean>, timeoutMs: number): Promise<number> {
  const end = Date.now() + timeoutMs
  while (Date.now() < end) {
    if (await check()) return Date.now()
    await new Promise((r) => setTimeout(r, 200))
  }
  throw new Error(`not within ${timeoutMs} ms`)
}

test('khoá người ở BlueID: phiên web, thẻ desktop và kết nối SignalR bị ngắt trong 5 giây', async ({ browser, baseURL }) => {
  test.setTimeout(180_000)
  const base = baseURL!.replace(/\/$/, '')
  const portal = await blueIdPortal(browser)
  const found = await (await portal.get(`/admin/v1/users?top=5&search=${encodeURIComponent(PERSON)}`)).json()
  const blueIdUser = (found.data.items as { id: string; userPrincipalName: string; mail: string | null }[])
    .find((u) => u.userPrincipalName === PERSON || u.mail === PERSON)
  expect(blueIdUser, PERSON).toBeTruthy()

  // Web: signed in through the BFF; desktop: signed in, enrolled, listening on /hubs/sync.
  const web = await signIn(browser, PERSON)
  const desktop = await desktopSignIn(browser, base, PERSON)
  const deviceHeaders = { Authorization: `Bearer ${desktop.accessToken}`, 'X-BlueDrive-Device': desktop.deviceId }
  expect((await fetch(`${base}/api/v1/sync/roots`, { headers: deviceHeaders })).status).toBe(200)
  const cookie = (await web.context.cookies(base)).map((c) => `${c.name}=${c.value}`).join('; ')
  const webHub = await connect(`${base}/hubs/notifications`, { cookie })
  const syncHub = await connect(`${base}/hubs/sync?device=${desktop.deviceId}`, { accessToken: desktop.accessToken })

  let disabled = false
  try {
    const disable = await portal.post(`/admin/v1/users/${blueIdUser!.id}/disable`)
    expect(disable.ok(), await disable.text()).toBeTruthy()
    disabled = true
    const t0 = Date.now()

    const [webRefused, desktopRefused, webClosed, syncClosed] = await Promise.all([
      firstTime(async () => (await web.api.get('/api/v1/auth/me')).status() === 401, WITHIN_MS + 5_000),
      firstTime(async () => (await fetch(`${base}/api/v1/sync/roots`, { headers: deviceHeaders })).status === 401, WITHIN_MS + 5_000),
      Promise.race([webHub.closed, new Promise<number>((_, no) => setTimeout(() => no(new Error('web hub still open')), WITHIN_MS + 5_000))]),
      Promise.race([syncHub.closed, new Promise<number>((_, no) => setTimeout(() => no(new Error('sync hub still open')), WITHIN_MS + 5_000))]),
    ])
    const after = { webRefused: webRefused - t0, desktopRefused: desktopRefused - t0, webClosed: webClosed - t0, syncClosed: syncClosed - t0 }
    console.log('revocation after (ms):', JSON.stringify(after))
    for (const [what, ms] of Object.entries(after)) expect(ms, what).toBeLessThan(WITHIN_MS)

    // The desktop is told why and how to come back (contract 7.6): a re-challenge with the claims for its next sign-in at BlueID.
    const refused = await fetch(`${base}/api/v1/sync/roots`, { headers: deviceHeaders })
    const challenge = refused.headers.get('www-authenticate') ?? ''
    expect(challenge).toContain('error="insufficient_claims"')
    expect(challenge).toContain('token revoked: user_disabled')
    expect(challenge).toMatch(/claims="[\w-]+"/)
  } finally {
    if (disabled) await portal.post(`/admin/v1/users/${blueIdUser!.id}/enable`)
    await webHub.hub.stop().catch(() => {})
    await syncHub.hub.stop().catch(() => {})
    await web.context.close()
    await portal.dispose()
  }
})

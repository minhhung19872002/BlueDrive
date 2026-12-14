import { expect, request, type APIRequestContext, type Browser, type BrowserContext, type Page } from '@playwright/test'

/**
 * Sign-in is BlueID's (docs/chuyen-sang-blueid.md): the e2e run signs people in at a BlueID dev (BlueID docs/12, tenant acme.test) and
 * keeps the BlueDrive session cookie. The API calls of the tests go through that cookie with the CSRF header, as the web does.
 *   E2E_BLUEID_USER      administrator (BlueID app role Drive.Admin + Site.Admin), default admin@acme.test
 *   E2E_BLUEID_MEMBERS   four other licensed people, comma separated (the offboarding test deactivates the fourth in BlueDrive)
 *   E2E_BLUEID_PASSWORD  their password (BlueID dev: the sample password of docs/12 section 5)
 *   E2E_BLUEID_HOST      BlueID's host name, default id.blue.test (BlueID dev); the trial VM's is in its BLUEID_HOSTNAME
 */
export const ADMIN = process.env.E2E_BLUEID_USER ?? 'admin@acme.test'
export const MEMBERS = (process.env.E2E_BLUEID_MEMBERS ?? 'ana.nguyen@acme.test,ana.wang@acme.test,bjorn.sato@acme.test,chloe.le@acme.test').split(',').map((s) => s.trim())
export const PASSWORD = process.env.E2E_BLUEID_PASSWORD ?? ''
export const ADMIN_STATE = 'e2e/.auth/admin.json'
export const BLUEID_HOST = process.env.E2E_BLUEID_HOST ?? 'id.blue.test'
/** True while the browser is on BlueID (its sign-in pages), not on BlueDrive. */
export const atBlueId = (url: URL) => url.host === BLUEID_HOST || url.host.startsWith(`${BLUEID_HOST}:`)
export const CSRF = { 'X-BlueDrive-Csrf': '1' }

/** On BlueID's sign-in page (after BlueDrive sent the browser there): user name, then password. */
export async function signInAtBlueId(page: Page, user: string) {
  expect(PASSWORD, 'E2E_BLUEID_PASSWORD').not.toBe('')
  await page.waitForURL((url) => atBlueId(url) && url.pathname.startsWith('/login'), { timeout: 30_000 })
  await page.fill('input[name=UserName]', user)
  await page.getByRole('button', { name: /next|tiếp/i }).click()
  await page.locator('input[type=password]').fill(PASSWORD)
  await page.locator('button[type=submit]').first().click()
  await page.waitForURL((url) => !atBlueId(url), { timeout: 30_000 })
}

/** API calls as the administrator (the session saved by auth.setup.ts). */
export function adminApi(baseURL: string | undefined): Promise<APIRequestContext> {
  return request.newContext({ baseURL, storageState: ADMIN_STATE, extraHTTPHeaders: CSRF, ignoreHTTPSErrors: true })
}

export interface Person {
  email: string
  id: string
  ws: string
  context: BrowserContext
  page: Page
  /** API calls as this person (the cookies of their sign-in + CSRF header). */
  api: APIRequestContext
}

/**
 * A person signed in at BlueID in a context of their own; their first sign-in also creates them in BlueDrive. The browser context carries
 * no extra header (it would reach other origins too — fonts, ONLYOFFICE's api.js — and fail their CORS checks); API calls go through a
 * request context with the same cookies and the CSRF header.
 */
export async function signIn(browser: Browser, email: string): Promise<Person> {
  const context = await browser.newContext({ storageState: { cookies: [], origins: [] }, ignoreHTTPSErrors: true })
  // Vietnamese interface, as in the admin's saved state (auth.setup.ts).
  await context.addInitScript(() => localStorage.setItem('bd.language', 'vi'))
  const page = await context.newPage()
  await page.goto('/')
  await signInAtBlueId(page, email)
  const api = await request.newContext({
    baseURL: new URL(page.url()).origin, storageState: await context.storageState(), extraHTTPHeaders: CSRF, ignoreHTTPSErrors: true,
  })
  const me = await (await api.get('/api/v1/auth/me')).json()
  return { email, id: me.id, ws: me.personalWorkspaceId, context, page, api }
}

/** Gives a person exactly these BlueDrive roles (codes), as an administrator does on the users screen. */
export async function setRoles(admin: APIRequestContext, userId: string, codes: string[]) {
  const roles = (await (await admin.get('/api/v1/roles')).json()) as { id: string; code: string }[]
  const ids = roles.filter((r) => codes.includes(r.code)).map((r) => r.id)
  expect(ids.length, `roles ${codes.join(', ')}`).toBe(codes.length)
  await setRoleIds(admin, userId, ids)
}

export async function setRoleIds(admin: APIRequestContext, userId: string, ids: string[]) {
  const r = await admin.put(`/api/v1/users/${userId}/roles`, { data: { roleIds: ids } })
  expect(r.ok(), await r.text()).toBeTruthy()
}

/** The person's BlueDrive role ids (to restore them after a test). */
export async function roleIdsOf(admin: APIRequestContext, userId: string): Promise<string[]> {
  const u = await (await admin.get(`/api/v1/users/${userId}`)).json()
  return (u.roles as { id: string }[]).map((r) => r.id)
}

/**
 * A person of the test tenant for a multi-person test: signed in at BlueID in their own browser context, given exactly one BlueDrive role
 * (restored by `releaseTestUser`). Everything the person does — pages and API calls (`u.person.api`) — goes through their one browser
 * context: the BlueDrive session cookie is renewed as it is used, so a copy of it in another context soon stops working.
 */
export interface TestUser {
  id: string
  username: string
  fullName: string
  ws: string
  person: Person
  /** BlueDrive role ids before the test. */
  roles: string[]
}

export async function testUser(browser: Browser, admin: APIRequestContext, email: string, roleCode: string): Promise<TestUser> {
  const person = await signIn(browser, email)
  const me = await (await person.api.get('/api/v1/auth/me')).json()
  const before = await roleIdsOf(admin, me.id)
  await setRoles(admin, me.id, [roleCode])
  return {
    id: me.id,
    username: email,
    fullName: me.fullName,
    ws: me.personalWorkspaceId,
    person,
    roles: before,
  }
}

/** Removes what the run made in the person's Drive (names carrying `stamp`, or `extra`), restores their roles, closes their browser. */
export async function releaseTestUser(admin: APIRequestContext, u: TestUser, stamp: string, extra: (name: string) => boolean = () => false) {
  const listed = await (await u.person.api.get(`/api/v1/workspaces/${u.ws}/items?pageSize=100`)).json()
  const refs = ((listed.items ?? []) as { type: string; id: string; name: string }[])
    .filter((i) => i.name.includes(stamp) || extra(i.name))
    .map((i) => ({ type: i.type, id: i.id }))
  if (refs.length) {
    await u.person.api.post('/api/v1/items/delete', { data: { items: refs } })
    for (let i = 0; i < 2; i++) await u.person.api.post('/api/v1/trash/purge', { data: refs })
  }
  await setRoleIds(admin, u.id, u.roles)
  await u.person.api.dispose()
  await u.person.context.close()
}

/** A new page in the person's own browser context (the test may close the page, not the context). */
export async function pageOf(u: TestUser): Promise<Page> {
  const page = await u.person.context.newPage()
  await page.goto('/')
  return page
}

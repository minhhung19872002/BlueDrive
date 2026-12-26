import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join } from 'node:path'
import type { Page, Route } from '@playwright/test'
import { buildSamples } from './sampleData'

/**
 * A stand-in for the BlueDrive API so the layout checks run without a server or BlueID. Every GET the web code makes is
 * answered with a sample of the type it expects (sampleData.ts); the signed-in person and the licences are fixed here so
 * every menu entry and screen is reachable. Writes answer 200 with an empty object.
 */

const SRC = join(import.meta.dirname, '..', '..', 'src')
const PERSON = 'Nguyễn Thị Phương Thảo (Phòng Kế hoạch – Tài chính)'

function walk(dir: string, out: string[] = []): string[] {
  for (const name of readdirSync(dir)) {
    const path = join(dir, name)
    if (statSync(path).isDirectory()) walk(path, out)
    else if (/\.tsx?$/.test(name)) out.push(path)
  }
  return out
}

/** Every permission code the web code checks, so the person sees every screen. */
function permissions(): string[] {
  const found = new Set<string>()
  for (const file of walk(SRC))
    for (const m of readFileSync(file, 'utf8').matchAll(/['"]([a-z]+(?:\.[a-z]+)?\.(?:view|upload|edit|delete|share|approve|admin|manage|create))['"]/g))
      found.add(m[1])
  return [...found]
}

export const IDS = {
  workspace: '11111111-1111-4111-8111-111111111111',
  personal: '22222222-2222-4222-8222-222222222222',
  file: '33333333-3333-4333-8333-333333333333',
  user: '55555555-5555-4555-8555-555555555555',
  site: 'intranet',
}

export const me = {
  id: IDS.user,
  username: 'phuongthao.nguyen',
  fullName: PERSON,
  email: 'phuongthao.nguyen@population-data-centre.example.org',
  phone: '+84 912 345 678',
  organizationId: null,
  organizationName: 'Trung tâm Thông tin, Chuyển đổi số và Dịch vụ dân số',
  position: 'Deputy head of planning and finance',
  avatarFileId: null,
  roles: ['admin'],
  permissions: permissions(),
  quotaBytes: 50 * 1024 ** 3,
  usedBytes: 37.4 * 1024 ** 3,
  lastLoginAt: '2026-12-14T03:00:00Z',
  personalWorkspaceId: IDS.personal,
  isGuest: false,
}

/** Answers that must be exact (who is signed in, what is licensed); everything else comes from the types. */
const FIXED: [RegExp, unknown][] = [
  [/^\/api\/v1\/auth\/me$/, me],
  [/^\/api\/v1\/auth\/mode$/, { mode: 'blueid' }],
  [/^\/api\/v1\/me\/entitlements$/, { sites: true, siteCreation: 'everyone', canCreateSites: true, canAdministerSites: true }],
  [/^\/api\/v1\/platform$/, { operator: true }],
  // They would stand on top of every screen; orgMessages.layout.ts shows them.
  [/^\/api\/v1\/launcher\/messages$/, { items: [] }],
  // The public file request page reads through its own client (publicApi), which the samples do not cover.
  [
    /^\/api\/v1\/public\/s\/[^/]+\/request$/,
    {
      folderName: 'Quarterly budget review for the provincial population data centre — final revised version',
      requestedByName: PERSON,
      organizationName: 'Trung tâm Thông tin, Chuyển đổi số và Dịch vụ dân số',
      expiresAt: '2026-12-31T10:00:00Z',
    },
  ],
]

/** Of a union (`'space' | 'file'`) a sample has the member the compiler met first, which changes with unrelated code: a test that needs one says which. */
export const samples = buildSamples()
/** One active announcement is enough to measure its banner; six would push every screen below the fold of the screenshots. */
const banner = samples.find((s) => s.method === 'GET' && s.pattern.test('/api/v1/announcements/active'))?.body as unknown[] | undefined
if (banner) FIXED.push([/^\/api\/v1\/announcements\/active$/, banner.slice(0, 1)])
// A site looked up by its address: the site itself, never an earlier address (a sample redirect would leave every site screen empty).
const lookup = samples.find((s) => s.method === 'GET' && s.pattern.test(`/api/v1/sites/by-alias/${IDS.site}`))?.body as { site?: unknown } | undefined
/** The site every site screen shows, for tests that change a part of it. */
export const siteSample = (lookup?.site ?? {}) as Record<string, unknown>
if (lookup?.site) FIXED.push([/^\/api\/v1\/sites\/by-alias\/[^/]+$/, { site: lookup.site, redirectTo: null }])

/** Paths the screens asked for that no `api.get<T>` in the sources names (worth a look when a screen looks empty). */
export const unknownPaths = new Set<string>()

/** The desktop app offered by the server: fills /desktop-app and shows "Sync" above the files (OD-106). */
const desktopReleases = {
  product: 'BlueDrive Desktop',
  channels: {
    beta: {
      version: '1.0.0-beta.5', publishedAt: '2026-12-01T10:00:00Z', runtime: 'win-x64', minimumOs: 'Windows 10 1809 (17763)',
      setup: { file: 'BlueDriveSetup-beta.exe', size: 85_000_000, sha256: 'a'.repeat(64) },
      msix: { file: 'BlueDrive-beta.msix', size: 73_000_000, sha256: 'b'.repeat(64) },
      notes: null,
    },
  },
}

export async function mockApi(page: Page) {
  await page.route('**/downloads/desktop/releases.json', (r) => r.fulfill({ json: desktopReleases }))
  await page.route(/\/(api\/v1|hubs|signin-oidc|bff)\b/, async (route: Route) => {
    const url = new URL(route.request().url())
    if (!url.pathname.startsWith('/api/v1')) return route.fulfill({ status: 204 })
    const method = route.request().method()
    if (method === 'POST') {
      const query = samples.find((s) => s.method === 'POST' && s.pattern.test(url.pathname))
      return route.fulfill({ status: 200, json: query?.body ?? {} })
    }
    if (method !== 'GET') return route.fulfill({ status: 200, json: {} })
    const fixed = FIXED.find(([p]) => p.test(url.pathname))
    if (fixed) return route.fulfill({ status: 200, json: fixed[1] })
    const known = samples.find((s) => s.method === 'GET' && s.pattern.test(url.pathname))
    if (!known) unknownPaths.add(url.pathname)
    return route.fulfill({ status: 200, json: known?.body ?? {} })
  })
}

import { expect, test } from '@playwright/test'
import { mockApi, samples } from './mockApi'

/** OD-067 — sharing with someone outside by email: what the visitor does, and the list in the share dialog. */
const FILE = '11111111-1111-1111-1111-111111111111'

test('a visitor opens the link with the code sent to their address, also after a reload', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const calls: unknown[] = []
  await page.route(/\/api\/v1\/public\/s\/tok(\?|$)/, (r) =>
    r.fulfill({ json: { name: 'Bids', resourceType: 'folder', sizeBytes: 0, mediaType: null, mimeType: null, extension: null, allowDownload: true, requireLogin: false, expiresAt: null, sharedByName: 'Lan', organizationName: null, allowEdit: false, needsCode: !r.request().url().includes('access=a1') } }))
  await page.route('**/api/v1/public/s/tok/open', (r) => {
    calls.push('open')
    return r.fulfill({ status: 400, json: { detail: 'no' } })
  })
  await page.route('**/api/v1/public/s/tok/code', (r) => {
    calls.push(r.request().postDataJSON())
    return r.fulfill({ status: 204 })
  })
  await page.route('**/api/v1/public/s/tok/verify', (r) => {
    const body = r.request().postDataJSON() as { code: string }
    calls.push(body)
    return body.code === '12345678'
      ? r.fulfill({ json: { accessToken: 'a1', expiresAt: new Date(Date.now() + 4 * 3600_000).toISOString(), allowDownload: true } })
      : r.fulfill({ status: 400, json: { detail: 'The code is wrong or has expired.' } })
  })
  await page.route('**/api/v1/public/s/tok/items?*', (r) =>
    r.fulfill({ json: { folderName: 'Bids', breadcrumb: [{ id: 'f', name: 'Bids' }], items: [] } }))

  await page.goto('/s/tok')
  await page.getByLabel('Email').fill('not an address')
  await page.getByRole('button', { name: 'Send code' }).click()
  await expect(page.getByText('Enter a valid email address.')).toBeVisible()
  await page.getByLabel('Email').fill('an@partner.example ')
  await page.getByRole('button', { name: 'Send code' }).click()
  await expect(page.getByRole('status')).toContainText('an@partner.example')
  await page.getByLabel('Code').fill('00000000')
  await page.getByRole('button', { name: 'Open' }).click()
  await expect(page.getByText('The code is wrong or has expired.')).toBeVisible()
  await page.getByLabel('Code').fill('1234 5678')
  await page.getByRole('button', { name: 'Open' }).click()
  await expect(page.getByText('This folder is empty.')).toBeVisible()
  expect(calls).toEqual([{ email: 'an@partner.example' }, { email: 'an@partner.example', code: '00000000' }, { email: 'an@partner.example', code: '12345678' }])
  // The proof lasts as long as the server lets it: no second code for a reload.
  await page.reload()
  await expect(page.getByText('This folder is empty.')).toBeVisible()
  expect(calls).toHaveLength(3)
})

test('the share dialog lists people outside and takes one off', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  let emails = ['an@partner.example', 'a-very-long-address-that-has-to-wrap-somewhere@a-long-partner-domain.example']
  const removed: string[] = []
  await page.route(/\/api\/v1\/share-links\?.*invited=true/, (r) =>
    r.fulfill({ json: [{ id: 'l9', url: '/s/x', status: 'active', scope: 'invited', levelName: 'Viewer', emails, people: [], createdAt: '2026-01-01T00:00:00Z', expiresAt: null }] }))
  await page.route(/\/api\/v1\/share-links\/l9\/invites\?/, (r) => {
    const gone = new URL(r.request().url()).searchParams.get('email')!
    removed.push(gone)
    emails = emails.filter((e) => e !== gone)
    return r.fulfill({ status: 204 })
  })
  // A file: people outside are listed for files and folders only, and the sample's kind is any of the possible ones.
  await page.route(new RegExp(`/api/v1/items/${FILE}/permissions$`), (r) => {
    const sample = samples.find((x) => x.method === 'GET' && x.pattern.test(new URL(r.request().url()).pathname))?.body as object
    return r.fulfill({ json: { ...sample, kind: 'file' } })
  })
  await page.route(new RegExp(`/api/v1/files/${FILE}(\\?|$)`), (r) =>
    r.fulfill({
      json: {
        id: FILE, name: 'beach.png', workspaceId: 'w', folderId: 'd', extension: 'png', mimeType: 'image/png', mediaType: 'image', sizeBytes: 70, access: { canDownload: true, canEdit: true, workspaceLocked: false },
        contentBlocked: false, watermark: false, isStarred: false, tags: [], path: [], catalogs: [], previewUrl: null, thumbnailUrl: null, scanStatus: 'clean', versions: [],
      },
    }))
  await page.goto(`/files/${FILE}`)
  await page.getByRole('button', { name: 'Share' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByText('an@partner.example')).toBeVisible()
  await page.setViewportSize({ width: 390, height: 844 })
  // Everything stays inside the dialog (named, so that a failure says what doesn't).
  await expect
    .poll(() => dialog.evaluate((d) => {
      const edge = d.getBoundingClientRect().right + 1
      return [...d.querySelectorAll('*')].filter((e) => e.getBoundingClientRect().right > edge).map((e) => `${e.tagName}.${e.getAttribute('class')} ${(e.textContent ?? '').slice(0, 30)}`)
    }))
    .toEqual([])
  await dialog.getByRole('button', { name: 'Stop sharing with an@partner.example' }).click()
  await page.getByRole('button', { name: 'Confirm' }).click()
  await expect(dialog.getByText('an@partner.example')).toHaveCount(0)
  expect(removed).toEqual(['an@partner.example'])
})

import { expect, test } from '@playwright/test'
import { IDS, mockApi } from './mockApi'

/** OD-130 — a file is handed to Word on the computer; while someone has it open there, the web editor says so. */
test('a Word file opens in the desktop app from its menu', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const asked: string[] = []
  await page.route(/\/files\/[^/]+\/desktop-link$/, (r) => {
    asked.push(r.request().method())
    // An address nothing answers to: the test's browser has no Word.
    return r.fulfill({ json: { uri: 'ms-word:ofe|u|http://127.0.0.1/dav/x/plan.docx', canEdit: true, expiresAt: '2026-12-24T00:00:00Z' } })
  })
  await page.route(/\/office\/config\//, (r) =>
    r.fulfill({ json: { provider: 'onlyoffice', apiScriptUrl: '/none.js', config: {}, mode: 'view', lockedBy: 'Lan Tran' } }))
  const file = {
    id: IDS.file, type: 'file', name: 'plan.docx', workspaceId: 'w', folderId: null, parentId: null, extension: 'docx', mimeType: 'application/msword', mediaType: 'document', sizeBytes: 10,
    createdAt: '2026-01-01T00:00:00Z', updatedAt: null, isStarred: false, hasThumbnail: false, contentBlocked: false, watermark: false,
    access: { canView: true, canDownload: true, canEdit: true, workspaceLocked: false },
  }
  await page.route(/\/api\/v1\/files\/[0-9a-f-]{36}$/, (r) => r.fulfill({ json: file }))
  await page.route(/\/api\/v1\/recent\?/, (r) => r.fulfill({ json: [file] }))
  await page.goto(`/files/${IDS.file}/edit?view=true`)
  await expect(page.getByText('Lan Tran has this file open in a desktop app')).toBeVisible()
  await page.getByRole('button', { name: 'Open in Word (desktop)' }).click()
  await expect(page.getByText('Opening in Word.', { exact: false })).toBeVisible()
  expect(asked).toEqual(['POST'])

  await page.goto('/recent')
  await page.getByText('plan.docx').first().click({ button: 'right' })
  await page.getByRole('menuitem', { name: 'Open in Word (desktop)' }).click()
  await expect.poll(() => asked.length).toBe(2)
})

import { expect, test } from '@playwright/test'
import { IDS, mockApi } from './mockApi'

/**
 * The organisation opens documents in BlueOffice: what BlueOffice edits goes there; a type it only shows (OpenDocument) is still edited
 * in the built-in editor, so that turning BlueOffice on takes nothing away.
 */
for (const [extension, address] of [
  ['docx', `/files/${IDS.file}/office`],
  ['odt', `/files/${IDS.file}/edit`],
  ['doc', `/files/${IDS.file}/office?action=view`],
] as const)
  test(`with BlueOffice preferred, a .${extension} file opens in the editor that suits it`, async ({ page }) => {
    page.setDefaultTimeout(15_000)
    await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
    await mockApi(page)
    await page.route(/\/wopi\/extensions$/, (r) =>
      r.fulfill({ json: { open: ['doc', 'docx', 'odt'], edit: ['docx'], create: ['docx'], preferred: true } }))
    const file = {
      id: IDS.file, type: 'file', name: `plan.${extension}`, workspaceId: 'w', folderId: null, parentId: null, extension, mimeType: 'application/octet-stream', mediaType: 'document', sizeBytes: 10,
      createdAt: '2026-01-01T00:00:00Z', updatedAt: null, isStarred: false, hasThumbnail: false, contentBlocked: false, watermark: false,
      access: { canView: true, canDownload: true, canEdit: true, workspaceLocked: false },
    }
    await page.route(/\/api\/v1\/files\/[0-9a-f-]{36}$/, (r) => r.fulfill({ json: file }))
    await page.route(/\/api\/v1\/recent\?/, (r) => r.fulfill({ json: [file] }))
    const types = page.waitForResponse(/\/wopi\/extensions$/)
    await page.goto('/recent')
    await types
    await page.getByText(`plan.${extension}`).first().click({ button: 'right' })
    await page.getByRole('menuitem', { name: /^Open in (editor|viewer)$/ }).click()
    await expect.poll(() => { const u = new URL(page.url()); return u.pathname + u.search }).toBe(address)
  })

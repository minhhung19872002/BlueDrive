import { expect, test } from '@playwright/test'
import { IDS, mockApi } from './mockApi'

/** SP-172 — a document set's folder: the shared values at the top, shared columns edited there, versions saved and restored. */
for (const width of [390, 1366]) {
  test(`a document set is edited, saved as a version and restored (${width}px)`, async ({ page }) => {
    page.setDefaultTimeout(15_000)
    await page.setViewportSize({ width, height: 900 })
    await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
    await mockApi(page)
    const column = (key: string, name: string, unique = false) => ({
      column: { id: key, libraryId: 'l', name, key, type: 'text', required: false, unique, defaultValue: null, validation: null, validationMessage: null, choices: [], catalogId: null, sortOrder: 1 },
      shared: key === 'customer',
      value: key === 'customer' ? 'A company with a long name that has to wrap on a small phone screen' : null,
    })
    const access = { canView: true, canDownload: true, canEdit: true, canUpload: true, canManage: true, canApprove: true, workspaceLocked: false, canShare: true, canDelete: true }
    const calls: Record<string, unknown> = {}
    await page.route(/\/workspaces\/[^/]+\/folder-info/, (r) =>
      r.fulfill({
        json: { id: 'f1', name: 'Contract 12', workspaceId: IDS.workspace, workspaceName: 'Legal', workspaceType: 'group', parentId: null, requiresApproval: false, breakInheritance: false, breadcrumb: [{ id: null, name: 'Legal' }, { id: 'f1', name: 'Contract 12' }], access, isDocumentSet: true },
      }),
    )
    await page.route(/\/folders\/f1\/document-set$/, (r) => {
      if (r.request().method() === 'PUT') {
        calls.save = r.request().postDataJSON()
        return r.fulfill({ status: 204 })
      }
      return r.fulfill({
        json: {
          id: 'f1', name: 'Contract 12', description: 'Everything about the contract', canEdit: true,
          columns: [column('customer', 'Customer'), column('stage', 'Stage'), column('code', 'Code', true)],
          versions: [{ id: 'v1', number: 1, comment: 'Before signing', createdAt: '2026-12-01T02:00:00Z', createdByName: 'Lan Tran', fileCount: 2 }],
        },
      })
    })
    await page.route(/\/document-set\/versions$/, (r) => {
      calls.capture = r.request().postDataJSON()
      return r.fulfill({ json: { number: 2 } })
    })
    await page.route(/\/document-set\/versions\/v1$/, (r) => r.fulfill({ json: [{ fileId: 'a', name: 'Annex.docx', path: 'Annexes', state: 'changed' }] }))
    await page.route(/\/document-set\/versions\/v1\/restore$/, (r) => r.fulfill({ json: { restored: 1, skipped: ['Lost.docx'] } }))

    await page.goto(`/workspaces/${IDS.workspace}?folder=f1`)
    const panel = page.getByRole('region', { name: 'Document set' })
    await expect(panel.getByText(/A company with a long name/)).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBe(0)

    await panel.getByRole('button', { name: 'Edit set' }).click()
    const edit = page.getByRole('dialog')
    await expect(edit.getByRole('checkbox', { name: 'Code' })).toHaveCount(0)
    await edit.getByRole('checkbox', { name: 'Stage' }).check()
    await edit.getByRole('textbox', { name: 'Stage' }).fill('Signed')
    await edit.getByRole('button', { name: 'Save', exact: true }).click()
    await expect.poll(() => calls.save).toMatchObject({ description: 'Everything about the contract', shared: { stage: 'Signed', customer: expect.stringContaining('A company') } })
    await expect(edit).toBeHidden()

    await panel.getByRole('button', { name: 'Set versions' }).click()
    const versions = page.getByRole('dialog')
    await versions.getByLabel('Comment (optional)').fill('Signed copy')
    await versions.getByRole('button', { name: 'Save version' }).click()
    await expect.poll(() => calls.capture).toEqual({ comment: 'Signed copy' })
    await versions.getByRole('button', { name: 'Expand row' }).click()
    await expect(versions.getByText('Annexes/Annex.docx')).toBeVisible()
    await versions.getByRole('button', { name: 'Restore', exact: true }).click()
    await page.getByRole('button', { name: 'OK', exact: true }).click()
    await expect(page.getByText(/Restored 1 files\. 1 not restored: Lost\.docx/)).toBeVisible()
  })
}

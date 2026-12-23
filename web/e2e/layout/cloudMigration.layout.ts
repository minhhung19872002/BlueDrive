import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'
import { pick } from './pick'

const C1 = '11111111-1111-1111-1111-111111111111', M1 = '22222222-2222-2222-2222-222222222222', SPACE = '33333333-3333-3333-3333-333333333333'

/** SP-307 — moving files from Google Workspace, Dropbox or Box: connect, choose people and shared drives, dry run, move, report. */
for (const width of [1440, 390])
  test(`moving data from another service at ${width}px`, async ({ page }) => {
    page.setDefaultTimeout(15_000)
    await page.setViewportSize({ width, height: 900 })
    await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
    await mockApi(page)
    const connections: Record<string, unknown>[] = []
    const migrations: Record<string, unknown>[] = []
    const sent: { call: string; body: unknown }[] = []
    await page.route(/\/api\/v1\/workspaces\/all/, (r) => r.fulfill({ json: { items: [{ id: SPACE, name: 'Accounting Space' }], total: 1, page: 1, pageSize: 50 } }))
    await page.route(/\/api\/v1\/migrations\/cloud/, (r) => {
      const req = r.request(), path = new URL(req.url()).pathname.split('/migrations/cloud')[1], call = `${req.method()} ${path}`
      if (req.method() !== 'GET') sent.push({ call, body: req.postDataJSON() })
      if (call === 'GET /connections') return r.fulfill({ json: connections })
      if (call === 'POST /connections') {
        connections.push({ id: C1, name: 'Old Google', provider: 'google', account: 'mover@old.iam.gserviceaccount.com', hasCredential: true, createdAt: '2026-12-23T01:00:00Z' })
        return r.fulfill({ json: connections[0] })
      }
      if (call.endsWith('/check')) return r.fulfill({ json: Object.assign(connections[0], { checkedAt: '2026-12-23T01:01:00Z' }) })
      if (call.endsWith('/shared-drives')) return r.fulfill({ json: [{ id: 'D1', name: 'Accounting' }] })
      if (call === 'GET ') return r.fulfill({ json: migrations })
      if (call === 'POST ') {
        migrations.push({ id: M1, connectionId: C1, provider: 'google', name: 'First group', status: 'created', progress: 0, createdAt: '2026-12-23T01:02:00Z', updatedAt: '2026-12-23T01:02:00Z', mappings: req.postDataJSON().mappings })
        return r.fulfill({ json: migrations[0] })
      }
      const totals = { folders: 1, files: 12, bytes: 5_000_000, updated: 0, unchanged: 0, renamed: 1, skipped: 1, failed: 0, shared: 3, versions: 9 }
      const run = { startedAt: '2026-12-23T01:03:00Z', finishedAt: '2026-12-23T01:04:00Z', totals, sources: [{ source: 'lan@old.test', target: 'lan@new.test', stats: totals, problems: ['Skipped /Survey: a Google form'] }] }
      return r.fulfill({ json: Object.assign(migrations[0], call.endsWith('/dry-run') ? { status: 'dry_run_done', dryRun: run } : { status: 'completed', lastRun: run }) })
    })
    await page.goto('/admin/migration')
    await expect(page.getByRole('button', { name: 'New migration' })).toBeDisabled({ timeout: 20_000 })

    await page.getByRole('button', { name: 'Add a connection' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByLabel('Name', { exact: true }).fill('Old Google')
    await dialog.getByLabel('Service account key (JSON)').fill('{"client_email":"a","private_key":"b"}')
    await dialog.getByLabel("Administrator's email").fill('admin@old.test')
    if (process.env.MIGRATION_SHOT) await page.screenshot({ path: `${process.env.MIGRATION_SHOT}/connection-${width}.png` })
    expect(await dialog.evaluate((e) => e.scrollWidth <= e.clientWidth + 1)).toBe(true)
    await dialog.getByRole('button', { name: 'Save' }).click()
    await expect(dialog).toHaveCount(0)
    await page.getByRole('button', { name: 'Check', exact: true }).click()
    await expect(page.getByText('Working', { exact: true })).toBeVisible()

    await page.getByRole('button', { name: 'New migration' }).click()
    await dialog.getByLabel('Name', { exact: true }).fill('First group')
    await dialog.getByLabel('People').fill('lan@old.test = lan@new.test\n\nminh@old.test')
    await dialog.getByRole('button', { name: 'Add a shared drive' }).click()
    await pick(dialog.getByRole('combobox', { name: 'Shared drives and team folders' }), 'Accounting')
    await pick(dialog.getByRole('combobox', { name: 'Space' }), 'Accounting Space')
    await expect(dialog.getByRole('checkbox', { name: 'Keep who has access' })).toBeChecked()
    await dialog.getByLabel('Older versions of each file').fill('5')
    if (process.env.MIGRATION_SHOT) await page.screenshot({ path: `${process.env.MIGRATION_SHOT}/migration-${width}.png` })
    await dialog.getByRole('button', { name: 'Create' }).click()
    await expect(dialog).toHaveCount(0)
    expect(sent.find((s) => s.call === 'POST ')?.body).toEqual({
      connectionId: C1, name: 'First group', options: { sharing: true, versions: 5 },
      mappings: [
        { source: 'lan@old.test', shared: false, targetEmail: 'lan@new.test' }, { source: 'minh@old.test', shared: false, targetEmail: null },
        { source: 'D1', shared: true, sourceName: 'Accounting', targetWorkspaceId: SPACE },
      ],
    })
    await expect(page.getByText('2 people, 1 shared drives')).toBeVisible()

    await page.getByRole('button', { name: 'Dry run' }).click()
    await expect(page.getByText('Dry run done')).toBeVisible()
    await page.getByRole('button', { name: 'Move', exact: true }).click()
    await page.getByRole('tooltip').getByRole('button', { name: 'OK' }).click()
    await expect(page.getByText('Done', { exact: true })).toBeVisible()
    await page.getByRole('button', { name: 'Report' }).click()
    await dialog.getByRole('button', { name: /expand/i }).first().click()
    await expect(dialog.getByText('Skipped /Survey: a Google form')).toBeVisible()
    if (process.env.MIGRATION_SHOT) await page.screenshot({ path: `${process.env.MIGRATION_SHOT}/report-${width}.png` })
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1)).toBe(true)
  })

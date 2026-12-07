import { expect, test } from '@playwright/test'
import { CSRF } from './blueid'

/**
 * BlueSite admin center → "Move from Microsoft 365" (docs/chuyen-tu-microsoft365.md §7): add a connection, create a migration (a OneDrive
 * only, so nothing calls Microsoft Graph), open its report, forget the secret; a connection a migration uses cannot be deleted, an unused one
 * can — all through the screen.
 */
test('BlueSite admin center: Microsoft 365 migration tab', async ({ page }) => {
  test.setTimeout(90_000)
  await page.goto('/')
  const headers = { ...CSRF, 'Content-Type': 'application/json' }
  expect((await page.request.put('/api/v1/settings', { headers, data: { 'bluesite.enabled': true } })).ok()).toBeTruthy()
  const marker = `e2e${Date.now().toString(36)}`
  // The open Popconfirm (closed ones stay in the DOM, hidden).
  const confirm = () => page.locator('.ant-popconfirm:visible').getByRole('button', { name: /^(ok|đồng ý)$/i }).click()

  await page.goto('/sites/admin/sites?tab=m365')
  await expect(page.getByRole('tab', { name: /microsoft 365/i, selected: true })).toBeVisible({ timeout: 20_000 })

  // A connection: the IDs are GUIDs, the secret is stored and never shown again.
  await page.getByRole('button', { name: /thêm kết nối|add a connection/i }).click()
  const connection = page.getByRole('dialog')
  await connection.getByLabel(/^(tên|name)$/i).fill(`Tenant ${marker}`)
  await connection.getByLabel(/tenant id/i).fill('11111111-2222-3333-4444-555555555555')
  await connection.getByLabel(/client id/i).fill('66666666-7777-8888-9999-000000000000')
  await connection.getByLabel(/client secret/i).fill(`secret-${marker}`)
  await connection.getByRole('button', { name: /lưu|save/i }).click()
  await expect(connection).toBeHidden()
  const row = page.getByRole('row', { name: new RegExp(`Tenant ${marker}`) })
  await expect(row.getByText(/đã có secret|secret stored/i)).toBeVisible()
  await expect(page.getByText(`secret-${marker}`)).toHaveCount(0)

  // A certificate instead: BlueDrive keeps the private key, the browser gets only the public .cer to upload to Entra.
  await row.getByRole('button', { name: /^(tạo chứng chỉ|create a certificate)$/i }).click()
  const certificate = page.waitForEvent('download')
  await confirm()
  const cer = await certificate
  expect(cer.suggestedFilename()).toMatch(/\.cer$/)
  await expect(row.getByText(/chứng chỉ đến|certificate until/i)).toBeVisible()
  await expect(row.getByRole('button', { name: /^(tải \.cer|download \.cer)$/i })).toBeVisible()

  // A migration of one OneDrive.
  await page.getByRole('button', { name: /tạo lượt chuyển|new migration/i }).click()
  const migration = page.getByRole('dialog')
  await migration.getByLabel(/^(tên|name)$/i).fill(`Move ${marker}`)
  await migration.getByLabel(/^onedrive$/i).fill(`lan.anh@${marker}.test`)
  await migration.getByRole('button', { name: /^(tạo|create)$/i }).click()
  await expect(migration).toBeHidden()
  const run = page.getByRole('row', { name: new RegExp(`Move ${marker}`) })
  await expect(run.getByText(/mới tạo|created/i)).toBeVisible()
  await expect(run.getByText(/0 site, 1 OneDrive|0 sites, 1 OneDrives/i)).toBeVisible()

  // The report of a migration that has not run yet: nothing to look at.
  await run.getByRole('button', { name: /báo cáo|report/i }).click()
  const report = page.locator('.ant-drawer-section')
  await expect(report.getByText(new RegExp(`Move ${marker}`))).toBeVisible()
  await expect(report.getByText(/không có gì cần xem lại|nothing to look at/i)).toBeVisible()
  await report.getByRole('button', { name: /close|đóng/i }).first().click()

  // Forget the credentials: the report stays, so the connection stays too.
  await row.getByRole('button', { name: /xoá thông tin đăng nhập|forget the credentials/i }).click()
  await confirm()
  await expect(row.getByText(/chưa có thông tin đăng nhập|no credential/i)).toBeVisible()
  await row.getByRole('button', { name: /^(xoá|delete)$/i }).click()
  await confirm()
  await expect(page.getByText(/kết nối đã dùng cho lượt chuyển/i)).toBeVisible()
  await expect(row).toHaveCount(1)

  // An unused connection is deleted.
  await page.getByRole('button', { name: /thêm kết nối|add a connection/i }).click()
  const spare = page.getByRole('dialog')
  await spare.getByLabel(/^(tên|name)$/i).fill(`Spare ${marker}`)
  await spare.getByLabel(/tenant id/i).fill('11111111-2222-3333-4444-555555555555')
  await spare.getByLabel(/client id/i).fill('66666666-7777-8888-9999-000000000000')
  await spare.getByLabel(/client secret/i).fill('x')
  await spare.getByRole('button', { name: /lưu|save/i }).click()
  const unused = page.getByRole('row', { name: new RegExp(`Spare ${marker}`) })
  await unused.getByRole('button', { name: /^(xoá|delete)$/i }).click()
  await confirm()
  await expect(unused).toHaveCount(0)
})

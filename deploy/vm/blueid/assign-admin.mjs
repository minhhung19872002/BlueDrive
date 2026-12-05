// Gives a person of a BlueID tenant the BlueDrive administrator app roles (Drive.Admin, Site.Admin) through BlueID's own admin portal
// API, as a tenant administrator would in the portal (Người dùng → Vai trò ứng dụng). Run from the repository root (Playwright of web/):
//   BLUEID_URL=https://id.bluestar.com.vn BLUEID_ADMIN=admin@acme.test BLUEID_PASSWORD=… DRIVE_RESOURCE=https://bluedrive.bluestar.com.vn \
//   [BLUEID_PERSON=admin@acme.test] [BLUEID_HOST_RULE="MAP id.blue.test 127.0.0.1"] node deploy/vm/blueid/assign-admin.mjs [--remove]
import { createRequire } from 'node:module'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const here = path.dirname(fileURLToPath(import.meta.url))
const { chromium } = createRequire(path.join(here, '../../../web/package.json'))('@playwright/test')
const need = (k) => process.env[k] || (() => { throw new Error(`Thiếu ${k}`) })()
const url = need('BLUEID_URL').replace(/\/$/, '')
const admin = need('BLUEID_ADMIN')
const person = process.env.BLUEID_PERSON || admin
const resource = need('DRIVE_RESOURCE')
const remove = process.argv.includes('--remove')

const args = process.env.BLUEID_HOST_RULE ? [`--host-resolver-rules=${process.env.BLUEID_HOST_RULE}`] : []
const browser = await chromium.launch({ args })
try {
  const page = await (await browser.newContext({ ignoreHTTPSErrors: !!process.env.BLUEID_HOST_RULE })).newPage()
  await page.goto(`${url}/portal/`)
  await page.waitForURL(/login/, { timeout: 30_000 })
  await page.fill('input[name=UserName]', admin)
  await page.getByRole('button', { name: /next|tiếp/i }).click()
  await page.locator('input[type=password]').fill(need('BLUEID_PASSWORD'))
  await page.locator('button[type=submit]').first().click()
  await page.waitForURL(/portal/, { timeout: 30_000 })
  // The portal's own calls: cookie of the session + its CSRF header on writes.
  const call = (u, method = 'GET', body) => page.evaluate(async ([u, method, body]) => {
    const h = { Accept: 'application/json' }
    if (method !== 'GET') { h['X-BlueID-CSRF'] = '1'; h['Content-Type'] = 'application/json' }
    const r = await fetch(u, { method, headers: h, credentials: 'same-origin', body: body ? JSON.stringify(body) : undefined })
    return { status: r.status, body: await r.json().catch(() => null) }
  }, [u, method, body])
  const list = (r) => r.body?.data?.items ?? r.body?.data ?? []
  const drive = list(await call('/admin/v1/resources')).find((r) => JSON.stringify(r).includes(resource))
  if (!drive) throw new Error(`BlueID chưa có tài nguyên ${resource} (BID_RESOURCE_DRIVE)`)
  const user = list(await call(`/admin/v1/users?top=5&search=${encodeURIComponent(person)}`))[0]
  if (!user) throw new Error(`Không tìm thấy ${person}`)
  for (const role of ['Drive.Admin', 'Site.Admin']) {
    const r = await call(remove ? '/admin/v1/app-role-assignments/remove' : '/admin/v1/app-role-assignments', 'POST', { resourceId: drive.id, role, userId: user.id })
    const done = remove ? 'đã gỡ' : 'đã gán'
    console.log(`${person} ${role}: ${r.status === 200 ? done : `${r.status} ${JSON.stringify(r.body?.errors ?? r.body).slice(0, 160)}`}`)
  }
} finally {
  await browser.close()
}

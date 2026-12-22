import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

/** OD-098, SP-271 — a moment is chosen from the list of changes, previewed, then restored over as many calls as it takes. */
test('everything after a chosen change is undone', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const at = (minutesAgo: number) => new Date(Date.now() - minutesAgo * 60_000).toISOString()
  const deletedAt = at(30)
  const change = (seq: number, op: string, name: string, occurredAt: string, previousName: string | null = null) => ({ seq, op, itemType: 'file', name, previousName, by: 'Ann', occurredAt })
  const posted: string[] = []
  await page.route(/\/point-restore\/days/, (r) => r.fulfill({ json: [{ day: new Date().toISOString().slice(0, 10), changes: 3 }] }))
  await page.route(/\/point-restore\/changes/, (r) =>
    r.fulfill({ json: { items: [change(3, 'rename', 'new.txt', at(10), 'old.txt'), change(2, 'delete', 'plan.docx', deletedAt), change(1, 'create', 'first.txt', at(60))], nextBefore: null } }))
  await page.route(/\/point-restore\/preview/, (r) => r.fulfill({ json: { toTrash: 0, fromTrash: 1, moved: 0, renamed: 1, content: 0, unavailable: 2 } }))
  await page.route(/\/point-restore$/, (r) => {
    posted.push((r.request().postDataJSON() as { at: string }).at)
    return r.fulfill({ json: posted.length === 1 ? { done: 1, more: true, failed: 0, failedNames: [] } : { done: 1, more: false, failed: 1, failedNames: ['locked.docx'] } })
  })
  await page.setViewportSize({ width: 1366, height: 900 })
  await page.goto('/trash')
  await page.getByRole('button', { name: 'Restore to an earlier time' }).click()
  await expect(page.getByRole('button', { name: 'Restore', exact: true })).toBeDisabled()
  await page.getByRole('button', { name: 'Undo from here: plan.docx' }).click()
  await expect(page.locator('.bd-restore-undone')).toHaveCount(2)
  await expect(page.getByText('Back from the trash')).toBeVisible()
  await expect(page.getByText("2 items can't come back", { exact: false })).toBeVisible()
  await page.getByRole('button', { name: 'Restore', exact: true }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Restore', exact: true }).click()
  await expect(page.getByText('Restored. 2 changes undone.')).toBeVisible()
  await expect(page.getByText('locked.docx')).toBeVisible()
  expect(posted).toHaveLength(2)
  expect(posted[0]).toBe(posted[1])
  expect(new Date(posted[0]).getTime()).toBe(new Date(deletedAt).getTime() - 1)
})

/** OD-184 — the notification of an attack opens the page at the moment before it. */
test('a ransomware notice leads to the moment before the attack', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const asked: (string | null)[] = []
  await page.route(/\/point-restore\/preview/, (r) => {
    asked.push(new URL(r.request().url()).searchParams.get('at'))
    return r.fulfill({ json: { toTrash: 0, fromTrash: 0, moved: 0, renamed: 0, content: 20, unavailable: 0 } })
  })
  const at = new Date(Date.now() - 3_600_000)
  at.setMilliseconds(0)
  await page.goto(`/restore?workspace=w1&reason=ransomware&at=${at.toISOString().replace('.000Z', 'Z')}`)
  await expect(page.getByText('Signs of ransomware')).toBeVisible()
  await expect(page.getByText('Earlier content', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Restore', exact: true })).toBeEnabled()
  expect(asked[0]).toBe(at.toISOString())
})

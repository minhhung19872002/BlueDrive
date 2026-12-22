import { expect, test } from '@playwright/test'
import { IDS, mockApi, siteSample } from './mockApi'

/** SP-049 — a hub chooses its visitors; a joined site decides whether they may read it. */
test('a hub shares its visitors and a joined site lets them in', async ({ page }) => {
  page.setDefaultTimeout(15_000)
  await page.addInitScript(() => localStorage.setItem('bd.language', 'en'))
  await mockApi(page)
  const people = [{ id: 'p1', kind: 'user', name: 'An Nguyen' }, { id: 'g1', kind: 'group', name: 'Auditors' }]
  let state = { on: false, accepted: false, visitors: people }
  let isHub = true
  await page.route(/\/api\/v1\/sites\/by-alias\//, (r) => r.fulfill({ json: { site: { ...siteSample, isHub, hubId: isHub ? null : 'hub' }, redirectTo: null } }))
  await page.route(/\/api\/v1\/sites\/[^/]+\/hub-visitors$/, (r) => {
    if (r.request().method() === 'GET') return r.fulfill({ json: state })
    state = { ...state, accepted: (r.request().postDataJSON() as { on: boolean }).on }
    return r.fulfill({ status: 204 })
  })
  await page.route(/\/api\/v1\/hubs\/[^/]+\/visitors$/, (r) => {
    const body = r.request().postDataJSON() as { on: boolean; principalIds: string[] }
    state = { ...state, on: body.on, visitors: people.filter((p) => body.principalIds.includes(p.id)) }
    return r.fulfill({ status: 204 })
  })
  await page.setViewportSize({ width: 1366, height: 900 })
  await page.goto(`/sites/${IDS.site}/settings?tab=hub`)
  const share = page.getByRole('switch', { name: 'Share the visitors of this hub with its sites' })
  await share.click()
  await expect(share).toBeChecked()
  await page.getByRole('button', { name: 'Remove An Nguyen' }).click()
  await expect(page.getByText('An Nguyen')).toHaveCount(0)
  await expect(page.getByText('Auditors')).toBeVisible()
  expect(state).toMatchObject({ on: true, visitors: [{ id: 'g1' }] })

  isHub = false
  await page.reload()
  const accept = page.getByRole('switch', { name: "Let the hub's visitors read this site" })
  await expect(accept).not.toBeChecked()
  await accept.click()
  await expect(accept).toBeChecked()
  await expect(page.getByText('Auditors')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Remove Auditors' })).toHaveCount(0)
})

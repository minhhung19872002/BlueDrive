import { expect, test } from '@playwright/test'
import { mockApi } from './mockApi'

for (const [lang, w] of Object.entries({
  en: { help: 'Help', here: 'About this screen', first: 'Get deleted files back', search: 'Search help', words: 'scanned pdf', found: 'Find a file', take: 'Take me there', feedback: 'Send feedback', title: 'Send feedback about BlueDrive' },
  vi: { help: 'Trợ giúp', here: 'Về màn đang mở', first: 'Lấy lại tệp đã xoá', search: 'Tìm trong trợ giúp', words: 'pdf quet', found: 'Tìm một tệp', take: 'Mở màn này', feedback: 'Gửi góp ý', title: 'Góp ý về BlueDrive' },
}))
  /** OD-019 — help inside the app: about this screen first, searched without accents, a way to the screen, feedback at hand. */
  test(`help opens on any screen (${lang})`, async ({ page }) => {
    page.setDefaultTimeout(15_000)
    await page.addInitScript((l) => localStorage.setItem('bd.language', l), lang)
    await mockApi(page)
    await page.goto('/trash')
    await page.getByRole('button', { name: w.help, exact: true }).click()
    const panel = page.getByRole('dialog', { name: w.help })
    await expect(panel.getByRole('region', { name: w.here }).getByRole('button')).toHaveText([w.first])

    // Every article prints the interface's own labels, never their keys.
    const titles = await panel.locator('.bd-help-item').allTextContents()
    expect(titles.length).toBeGreaterThan(15)
    for (const title of titles) {
      await panel.locator('.bd-help-item', { hasText: title }).first().click()
      await expect(panel.getByRole('heading', { name: title })).toBeVisible()
      const text = await panel.locator('.ant-drawer-body').innerText()
      expect(text).not.toMatch(/\[\[|\]\]|\{\{|\b[a-z]+[A-Za-z]*\.[a-z]+[A-Za-z.]*\b(?<!\.exe)/)
      await panel.getByRole('button').filter({ has: page.locator('.anticon-arrow-left') }).click()
    }

    await panel.getByRole('searchbox', { name: w.search }).or(panel.getByRole('textbox', { name: w.search })).first().fill(w.words)
    await expect(panel.locator('.bd-help-item')).toHaveText([w.found])
    await panel.locator('.bd-help-item').click()
    await panel.getByRole('button', { name: w.take }).click()
    await expect(page).toHaveURL(/\/search$/)
    await expect(panel).toHaveCount(0)

    await page.getByRole('button', { name: w.help, exact: true }).click()
    await panel.getByRole('button', { name: w.feedback }).click()
    await expect(page.getByRole('dialog', { name: w.title })).toBeVisible()
  })

import { expect, test } from '@playwright/test'

/** "Gửi góp ý" in the person's menu (BlueAdmin contract 11.1): the feedback goes to the server; administrators read it in BlueAdmin. */
test('feedback is sent from the person menu', async ({ page }) => {
  await page.goto('/')
  await page.locator('.bd-user-button').click()
  await page.getByRole('menuitem', { name: /Gửi góp ý|Send feedback/ }).click()
  const dialog = page.getByRole('dialog', { name: /Góp ý về BlueDrive|Send feedback about BlueDrive/ })
  await expect(dialog).toBeVisible()

  // Text is required.
  await dialog.getByRole('button', { name: /^(Gửi|Send)$/ }).click()
  await expect(dialog.getByText(/Hãy viết nội dung góp ý|Write your feedback/)).toBeVisible()

  await dialog.getByText(/^(Báo lỗi|A problem)$/).click()
  await dialog.locator('.ant-rate-star').nth(3).locator('[role="radio"]').click()
  await dialog.getByLabel(/Nội dung góp ý|Your feedback/).fill(`E2E góp ý ${Date.now()}`)
  await dialog.getByRole('checkbox').check()
  const [sent] = await Promise.all([
    page.waitForResponse((r) => r.url().endsWith('/api/v1/feedback') && r.request().method() === 'POST'),
    dialog.getByRole('button', { name: /^(Gửi|Send)$/ }).click(),
  ])
  expect(sent.status()).toBe(200)
  const body = sent.request().postDataJSON() as { kind: string; rating: number; contactAllowed: boolean; platform: string }
  expect(body).toMatchObject({ kind: 'problem', rating: 4, contactAllowed: true, platform: 'web' })
  await expect(page.getByText(/Cảm ơn bạn, góp ý đã được gửi|Thank you, your feedback was sent/)).toBeVisible()
  await expect(dialog).toBeHidden()
})

import { expect, test as setup } from '@playwright/test'
import { ADMIN, ADMIN_STATE, signInAtBlueId } from './blueid'

setup('đăng nhập quản trị qua BlueID', async ({ page }) => {
  await page.goto('/')
  await signInAtBlueId(page, ADMIN)
  await expect(page.getByText(/Xin chào|Hello/)).toBeVisible({ timeout: 20_000 })
  // The app defaults to English; these suites find controls by their Vietnamese labels, so the saved state picks Vietnamese.
  await page.evaluate(() => localStorage.setItem('bd.language', 'vi'))
  await page.context().storageState({ path: ADMIN_STATE })
})

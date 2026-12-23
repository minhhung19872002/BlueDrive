import { expect, type Locator } from '@playwright/test'

/**
 * Chooses an option of an AntD Select. A click while the list is still opening is dropped by AntD (seen on a loaded machine, about one run
 * in six), so the choice is checked and made again.
 */
export async function pick(select: Locator, option: string) {
  const page = select.page()
  const box = page.locator('.ant-select').filter({ has: select })
  await expect(async () => {
    const item = page.locator('.ant-select-dropdown:not(.ant-select-dropdown-hidden) .ant-select-item-option', { hasText: option })
    if (!(await item.isVisible())) await select.click({ timeout: 2_000 })
    await item.click({ timeout: 2_000 })
    await expect(box).toContainText(option, { timeout: 1_000 })
  }).toPass({ timeout: 20_000 })
}

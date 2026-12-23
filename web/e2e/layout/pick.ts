import { expect, type Locator } from '@playwright/test'

/**
 * Chooses an option of an AntD Select. On a loaded machine about one click in six on a list that is still opening does nothing, so the
 * choice is checked and made again. `chosen` tells whether it was made; by default the Select shows the option.
 */
export async function pick(select: Locator, option: string, chosen?: () => boolean) {
  const page = select.page()
  const box = select.locator('xpath=ancestor::*[contains(concat(" ", @class, " "), " ant-select ")][1]')
  await expect(async () => {
    if (chosen?.()) return
    const item = page.locator('.ant-select-dropdown:not(.ant-select-dropdown-hidden) .ant-select-item-option', { hasText: option })
    if (!(await item.isVisible())) await select.click({ timeout: 2_000 })
    await item.click({ timeout: 2_000 })
    if (chosen) await expect.poll(chosen, { timeout: 1_000 }).toBe(true)
    else await expect(box).toContainText(option, { timeout: 1_000 })
  }).toPass({ timeout: 20_000 })
}

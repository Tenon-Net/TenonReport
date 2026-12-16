import { expect, type Page } from '@playwright/test';

/** 适配 Naive UI NSelect：点击触发器并在当前可见的弹出菜单中按文本匹配选择项。 */
export async function selectNaiveOption(page: Page, testId: string, optionText: string | RegExp): Promise<void> {
  const select = page.getByTestId(testId);
  await expect(select).toBeVisible();
  await select.click();
  const visibleMenus = page.locator('.n-base-select-menu:visible');
  await expect(visibleMenus).toHaveCount(1);
  await visibleMenus.locator('.n-base-select-option').filter({ hasText: optionText }).first().click();
  await expect(visibleMenus).toHaveCount(0);
}

/** 读取 Naive UI NSelect 当前可见下拉菜单中的全部选项文本（随后关闭菜单）。 */
export async function readNaiveOptions(page: Page, testId: string): Promise<string[]> {
  const select = page.getByTestId(testId);
  await expect(select).toBeVisible();
  await select.click();
  const visibleMenus = page.locator('.n-base-select-menu:visible');
  await expect(visibleMenus).toHaveCount(1);
  const texts = await visibleMenus.locator('.n-base-select-option').allInnerTexts();
  await page.keyboard.press('Escape');
  await expect(visibleMenus).toHaveCount(0);
  return texts;
}

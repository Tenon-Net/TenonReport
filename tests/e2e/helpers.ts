import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { expect, type Locator, type Page } from '@playwright/test';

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

/** 等待 PDF 查看器画布完成指定页码渲染并断言尺寸大于零。 */
export async function waitForPdfRendered(viewer: Locator, pageNumber = 1): Promise<void> {
  const canvas = viewer.getByTestId('tenon-pdf-canvas');
  await expect(canvas).toHaveAttribute('data-rendered-page', String(pageNumber), { timeout: 40_000 });
  const size = await canvas.evaluate((el: HTMLCanvasElement) => ({ w: el.width, h: el.height }));
  expect(size.w).toBeGreaterThan(0);
  expect(size.h).toBeGreaterThan(0);
}

/** 触发文件下载并计算下载字节流的 SHA-256 十六进制指纹。 */
export async function downloadAndHash(page: Page, trigger: () => Promise<void>): Promise<string> {
  const [download] = await Promise.all([page.waitForEvent('download'), trigger()]);
  const filePath = await download.path();
  if (!filePath) {
    throw new Error('下载文件未生成本地临时路径。');
  }

  const content = await readFile(filePath);
  return createHash('sha256').update(content).digest('hex');
}

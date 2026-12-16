import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { expect, test, type Locator, type Page } from '@playwright/test';
import { readNaiveOptions, selectNaiveOption } from './helpers';

async function waitForPdfRendered(viewer: Locator, pageNumber = 1): Promise<void> {
  const canvas = viewer.getByTestId('tenon-pdf-canvas');
  await expect(canvas).toHaveAttribute('data-rendered-page', String(pageNumber), { timeout: 40_000 });
  const size = await canvas.evaluate((el: HTMLCanvasElement) => ({ w: el.width, h: el.height }));
  expect(size.w).toBeGreaterThan(0);
  expect(size.h).toBeGreaterThan(0);
}

async function downloadAndHash(page: Page, trigger: () => Promise<void>): Promise<string> {
  const [download] = await Promise.all([page.waitForEvent('download'), trigger()]);
  const filePath = await download.path();
  expect(filePath).toBeTruthy();
  const content = await readFile(filePath!);
  return createHash('sha256').update(content).digest('hex');
}

test('巡检报告设计器：切换巡检模板、预览短/长中文多页样张、未授权图片与缺必填嵌套列定位', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByTestId('designer-template-name')).toHaveText('标准采购订单');

  // 切换到巡检报告模板，自动联动切换到巡检字段目录与巡检样例
  await selectNaiveOption(page, 'designer-template-select', '设施安全巡检报告');
  await expect(page.getByTestId('designer-template-name')).toHaveText('设施安全巡检报告');
  await expect(page.getByTestId('field-zones')).toBeVisible();

  const viewer = page.getByTestId('view-designer').getByTestId('tenon-viewer');

  // 短巡检样张（含受控示意图、勾选组、2 分区）
  await selectNaiveOption(page, 'designer-sample-select', '2 分区');
  await page.getByTestId('designer-preview').click();
  await expect(viewer.getByTestId('viewer-sha')).toBeVisible();
  const shortSha = await viewer.getByTestId('viewer-sha').getAttribute('data-sha256');
  expect(shortSha).toMatch(/^[0-9a-f]{64}$/);

  // 4 分区长中文跨页巡检样张（至少 4 页，支持翻页与同源下载）
  await selectNaiveOption(page, 'designer-sample-select', '4 分区');
  await page.getByTestId('designer-preview').click();
  await waitForPdfRendered(viewer, 1);
  await expect(viewer.getByTestId('viewer-page-info')).toContainText(/第 1 \/ [4-9]/);
  await viewer.getByTestId('viewer-next').click();
  await waitForPdfRendered(viewer, 2);
  await expect(viewer.getByTestId('viewer-page-info')).toContainText(/第 2 \/ [4-9]/);
  const longSha = await viewer.getByTestId('viewer-sha').getAttribute('data-sha256');
  expect(longSha).not.toBe(shortSha);
  const downloadedSha = await downloadAndHash(page, () => viewer.getByTestId('viewer-download').click());
  expect(downloadedSha).toBe(longSha);

  // 未授权图片资源键 → RESOURCE_NOT_AUTHORIZED，点击诊断聚焦到图片区块
  await selectNaiveOption(page, 'designer-sample-select', '未授权');
  await page.getByTestId('designer-preview').click();
  const unauthDiag = viewer.locator('[data-testid="diag-item"][data-code="RESOURCE_NOT_AUTHORIZED"]');
  await expect(unauthDiag).toBeVisible();
  await unauthDiag.click();
  await expect(page.getByTestId('prop-image-resource-field')).toHaveAttribute('data-value', 'diagramResourceKey');

  // 嵌套分组明细表缺必填实测值 → MISSING_REQUIRED_FIELD，点击诊断精准聚焦到分组内的嵌套列 col-z-val
  await selectNaiveOption(page, 'designer-sample-select', '缺少实测值');
  await page.getByTestId('designer-preview').click();
  const missingDiag = viewer.locator('[data-testid="diag-item"][data-code="MISSING_REQUIRED_FIELD"]');
  await expect(missingDiag).toBeVisible();
  await missingDiag.click();
  await expect(page.getByTestId('column-properties')).toHaveAttribute('data-column-id', 'col-z-val');
});

test('巡检报告详情页：多页长中文出件、正式归档不可变与受限巡检单权限拦截', async ({ page }) => {
  await page.goto('/');
  await page.getByTestId('nav-inspection').click();
  const viewer = page.getByTestId('view-inspection').getByTestId('tenon-viewer');

  await selectNaiveOption(page, 'inspection-select', 'INSP-2026-0208');
  await page.getByTestId('inspection-generate').click();
  await expect(viewer.getByTestId('viewer-version')).toContainText('v1');
  await waitForPdfRendered(viewer, 1);
  await expect(viewer.getByTestId('viewer-page-info')).toContainText(/第 1 \/ [4-9]/);

  // 下载文件指纹与展示指纹一致
  const shownSha = (await viewer.getByTestId('viewer-sha').getAttribute('data-sha256')) as string;
  const downloadedSha = await downloadAndHash(page, () => viewer.getByTestId('viewer-download').click());
  expect(downloadedSha).toBe(shownSha);

  // 修改用途备注触发旧结果提示并禁用归档按钮，恢复后正常归档
  await page.getByTestId('inspection-purpose-note').fill('修改备注未重生成');
  await expect(viewer.getByTestId('viewer-stale-banner')).toBeVisible();
  await expect(page.getByTestId('inspection-archive-confirm')).toBeDisabled();
  await page.getByTestId('inspection-purpose-note').fill('季度安全复核');
  await expect(viewer.getByTestId('viewer-stale-banner')).toBeHidden();

  await page.getByTestId('inspection-archive-confirm').click();
  await expect(page.getByTestId('inspection-archive-message')).toContainText('已归档');
  const row = page.getByTestId('inspection-archive-row');
  await expect(row).toHaveCount(1);
  const archiveId = (await row.getAttribute('data-archive-id')) as string;
  const archivedSha = await downloadAndHash(page, () => page.getByTestId(`inspection-archive-download-${archiveId}`).click());
  expect(archivedSha).toBe(shownSha);

  // 切换为业务用户：受限巡检单 INSP-RESTRICTED-900 不在列表中，直接访问其接口返回 403 FORBIDDEN
  await selectNaiveOption(page, 'host-role-select', '业务操作员');
  await expect(page.getByTestId('inspection-select')).toHaveAttribute('data-option-count', '2');
  const bizInspOptions = await readNaiveOptions(page, 'inspection-select');
  expect(bizInspOptions.join(' ')).not.toContain('INSP-RESTRICTED-900');

  const denied = await page.request.post('http://127.0.0.1:5189/api/inspections/INSP-RESTRICTED-900/render', {
    headers: { 'X-Demo-Role': 'business-user' },
    data: { templateKey: 'inspection-report-default' },
  });
  expect(denied.status()).toBe(403);
  expect((await denied.json()).error.code).toBe('FORBIDDEN');

  // 回到 2 分区短巡检报告确认业务用户可正常预览
  await selectNaiveOption(page, 'inspection-select', 'INSP-2026-0101');
  await page.getByTestId('inspection-generate').click();
  await waitForPdfRendered(viewer, 1);
  await expect(viewer.getByTestId('viewer-page-info')).toContainText('第 1 / 2 页');
});

test('巡检目录持久化与切换防串台：纯静态模板记住巡检目录、切换目录同步清空旧预览、出件模板按目录隔离', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByTestId('designer-template-name')).toHaveText('标准采购订单');
  const viewer = page.getByTestId('view-designer').getByTestId('tenon-viewer');

  // 先在采购单目录下生成一份预览
  await page.getByTestId('designer-preview').click();
  await expect(viewer.getByTestId('viewer-sha')).toBeVisible();

  // 手动切换为巡检字段目录：旧预览同步清空，样例下拉切到巡检样例 insp-short
  await selectNaiveOption(page, 'host-catalog-select', '巡检报告');
  await expect(viewer.getByTestId('viewer-sha')).toBeHidden();
  await expect(page.getByTestId('field-zones')).toBeVisible();
  await expect(page.getByTestId('designer-sample-select')).toHaveAttribute('data-value', 'insp-short');

  // 在巡检目录下新建纯静态空白模板（无任何字段绑定），保存草稿
  await page.getByTestId('designer-create-trigger').click();
  await page.getByTestId('host-new-template-name').fill('纯静态巡检封皮');
  await page.getByTestId('designer-create-blank').click();
  await expect(page.getByTestId('designer-template-name')).toHaveText('纯静态巡检封皮');

  await page.getByTestId('tab-structure').click();
  await page.getByTestId('add-title').click();
  await page.getByTestId('designer-save').click();
  await expect(page.getByTestId('designer-dirty')).toBeHidden();

  // 切回采购订单模板：目录自动回到 purchase-order
  await selectNaiveOption(page, 'designer-template-select', '标准采购订单');
  await expect(page.getByTestId('host-catalog-select')).toHaveAttribute('data-value', 'purchase-order');
  await expect(page.getByTestId('designer-sample-select')).toHaveAttribute('data-value', 'sample-5');

  // 重新打开纯静态巡检模板：服务端持久化的 catalogKey 精确恢复 inspection-report 目录与巡检样例
  await selectNaiveOption(page, 'designer-template-select', '纯静态巡检封皮');
  await expect(page.getByTestId('host-catalog-select')).toHaveAttribute('data-value', 'inspection-report');
  await page.getByTestId('tab-fields').click();
  await expect(page.getByTestId('field-zones')).toBeVisible();
  await expect(page.getByTestId('designer-sample-select')).toHaveAttribute('data-value', 'insp-short');

  // 使用巡检样例预览纯静态模板成功
  await page.getByTestId('designer-preview').click();
  await expect(viewer.getByTestId('viewer-sha')).toBeVisible();

  // 业务出件页按目录隔离已发布模板，避免误选另一业务目录的模板
  await page.getByTestId('nav-order').click();
  const orderTplOptions = await readNaiveOptions(page, 'order-template-select');
  expect(orderTplOptions.join(' ')).toContain('采购订单');
  expect(orderTplOptions.join(' ')).not.toContain('设施安全巡检报告');

  await page.getByTestId('nav-inspection').click();
  const inspTplOptions = await readNaiveOptions(page, 'inspection-template-select');
  expect(inspTplOptions.join(' ')).toContain('设施安全巡检报告');
  expect(inspTplOptions.join(' ')).not.toContain('采购订单');
});

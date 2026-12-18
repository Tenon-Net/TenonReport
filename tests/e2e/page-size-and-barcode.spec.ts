import { expect, test } from '@playwright/test';
import { selectNaiveOption } from './helpers';

test('自定义纸张预设与宽高编辑、矢量条码/二维码渲染、Code128 中文阻断建议与保存重开', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByTestId('tenon-designer')).toBeVisible();

  // 1. 新建空白模板，切换纸张规格预设至 100x100mm 方卡，再微调宽度为 110mm（自定义尺寸）
  await page.getByTestId('designer-create-trigger').click();
  await page.getByTestId('host-new-template-name').fill('E2E 纸张与矢量条码');
  await page.getByTestId('designer-create-blank').click();
  await expect(page.getByTestId('designer-template-name')).toHaveText('E2E 纸张与矢量条码');

  await selectNaiveOption(page, 'prop-page-preset', '100 × 100 mm');
  await expect(page.getByTestId('canvas-meta-bar')).toContainText('100×100 · 纵向 100 × 100 mm');
  await expect(page.getByTestId('prop-marginLeftMm')).toHaveValue('6');

  await page.getByTestId('prop-page-width').fill('110');
  await expect(page.getByTestId('canvas-meta-bar')).toContainText('自定义 · 纵向 110 × 100 mm');
  await expect(page.getByTestId('prop-page-preset')).toHaveAttribute('data-value', 'custom');

  // 2. 插入一维条码（默认绑定 orderNo）与二维码（设置复合模板与图注）
  await page.getByTestId('tab-structure').click();
  await page.getByTestId('add-barcode').click();
  await expect(page.getByTestId('prop-barcode-symbology')).toHaveAttribute('data-value', 'code128');
  await expect(page.getByTestId('prop-barcode-field')).toHaveAttribute('data-value', 'orderNo');

  await page.getByTestId('add-qrcode').click();
  await expect(page.getByTestId('prop-barcode-symbology')).toHaveAttribute('data-value', 'qrCode');
  await page.getByTestId('prop-barcode-template').fill('单号:{{orderNo}}|供应商:{{vendorName}}');
  await page.getByTestId('prop-barcode-caption').fill('扫码核验单据');

  // 3. 生成矢量 PDF 预览：应成功渲染 1 页且无错误
  const designerViewer = page.getByTestId('view-designer').getByTestId('tenon-viewer');
  await page.getByTestId('designer-preview').click();
  await expect(designerViewer.getByTestId('viewer-sha')).toBeVisible({ timeout: 30_000 });
  await expect(designerViewer.getByTestId('viewer-pagecount')).toContainText('共 1 页');

  // 4. 在 Code128 一维码中故意输入中文模板 -> 预览立即阻断并给出 qrCode 切换建议，点击诊断跳回输入框
  await page.locator('[data-kind="barcode"]').first().click();
  await page.getByTestId('prop-barcode-template').fill('采购单-{{orderNo}}');
  await page.getByTestId('designer-preview').click();
  await expect(designerViewer.getByTestId('viewer-sha')).toHaveCount(0);

  const errItem = designerViewer.locator('[data-testid="diag-item"][data-severity="error"]');
  await expect(errItem).toBeVisible();
  await expect(errItem.getByTestId('diag-suggestion')).toContainText('qrCode');

  await page.getByTestId('tree-page').click();
  await expect(page.getByTestId('prop-section-barcode')).toHaveCount(0);
  await errItem.click();
  await expect(page.getByTestId('prop-section-barcode')).toBeVisible();
  await expect(page.getByTestId('prop-barcode-template')).toBeFocused();

  // 5. 修复为纯 ASCII 模板后重新预览成功，保存草稿并刷新重开核验持久化
  await page.getByTestId('prop-barcode-template').fill('ORD-{{orderNo}}');
  await page.getByTestId('designer-preview').click();
  await expect(designerViewer.getByTestId('viewer-sha')).toBeVisible({ timeout: 30_000 });

  await page.getByTestId('designer-save').click();
  await expect(page.getByTestId('host-info')).toContainText('已保存草稿');

  await page.reload();
  await expect(page.getByTestId('tenon-designer')).toBeVisible();
  await selectNaiveOption(page, 'designer-template-select', 'E2E 纸张与矢量条码');
  await expect(page.getByTestId('canvas-meta-bar')).toContainText('自定义 · 纵向 110 × 100 mm');
  await expect(page.locator('[data-kind="barcode"]')).toHaveCount(2);
});

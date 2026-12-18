import { expect, test } from '@playwright/test';
import { selectNaiveOption } from './helpers';

test('模板语法提示、纯空格与非法日期阻断、失败清空旧预览、严格模式正式出件拦截及修复恢复', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByTestId('tenon-designer')).toBeVisible();
  await expect(page.getByTestId('designer-binding-mode')).toHaveAttribute('data-mode', 'compatible');

  // 复制默认采购单为独立测试模板，避免影响其他用例使用的标准采购订单种子模板
  await page.getByTestId('designer-create-trigger').click();
  await page.getByTestId('host-new-template-name').fill('严格校验与诊断样板');
  await page.getByTestId('designer-duplicate').click();
  await expect(page.getByTestId('designer-template-name')).toHaveText('严格校验与诊断样板');

  // 1. 在页脚右侧故意输入拼写错误的系统变量 {totalPage}，保存并刷新重开
  await page.getByTestId('tab-structure').click();
  await page.getByTestId('tree-page').click();
  await page.getByTestId('prop-footer-right').fill('第 {page} / {totalPage} 页');
  await page.getByTestId('designer-save').click();
  await expect(page.getByTestId('host-info')).toContainText('已保存草稿');

  await page.reload();
  await expect(page.getByTestId('tenon-designer')).toBeVisible();
  await selectNaiveOption(page, 'designer-template-select', '严格校验与诊断样板');
  await expect(page.getByTestId('prop-footer-right')).toHaveValue('第 {page} / {totalPage} 页');

  const designerViewer = page.getByTestId('view-designer').getByTestId('tenon-viewer');

  // 2. 兼容模式下使用常规 5 条数据预览：草稿预览允许出件，同时显示 Warning 与 {totalPages} 修正建议，点击可精准定位
  await selectNaiveOption(page, 'designer-sample-select', '5 条');
  await page.getByTestId('designer-preview').click();
  await expect(designerViewer.getByTestId('viewer-sha')).toBeVisible();
  await expect(page.getByTestId('designer-warn-count')).toContainText('1 项提示');

  const warnItem = designerViewer.locator('[data-testid="diag-item"][data-severity="warning"]');
  await expect(warnItem).toBeVisible();
  await expect(warnItem).toContainText('{totalPage}');
  await expect(warnItem.getByTestId('diag-suggestion')).toContainText('{totalPages}');

  // 先切换到标题区块离开页面面板，再点击 Warning 诊断跳回页脚右侧输入框
  await page.locator('[data-kind="title"]').first().click();
  await expect(page.getByTestId('prop-section-footer')).toHaveCount(0);
  await warnItem.click();
  await expect(page.getByTestId('prop-section-footer')).toBeVisible();
  await expect(page.getByTestId('prop-footer-right')).toBeFocused();

  // 3. 切换到“单号纯空格”异常数据集预览：必须阻断出件，且立即清除上一份成功的 PDF（禁止导出/打印旧结果）
  await selectNaiveOption(page, 'designer-sample-select', '单号纯空格');
  await page.getByTestId('designer-preview').click();
  await expect(page.getByTestId('host-error')).toBeVisible();
  await expect(designerViewer.getByTestId('viewer-sha')).toHaveCount(0);
  await expect(designerViewer.getByTestId('viewer-download')).toBeDisabled();
  await expect(designerViewer.getByTestId('viewer-print')).toBeDisabled();

  const blankDiag = designerViewer.locator('[data-testid="diag-item"][data-code="MISSING_REQUIRED_FIELD"]');
  await expect(blankDiag).toBeVisible();
  await expect(blankDiag).toContainText('orderNo');
  await blankDiag.click();
  await expect(page.getByTestId('grid-item-fg-order-no')).toBeVisible();

  // 4. 切换到“非法日期（2026-02-30）”异常数据集预览：必须报 FIELD_TYPE_MISMATCH 阻断
  await selectNaiveOption(page, 'designer-sample-select', '非法日期');
  await page.getByTestId('designer-preview').click();
  await expect(designerViewer.getByTestId('viewer-sha')).toHaveCount(0);
  const dateDiag = designerViewer.locator('[data-testid="diag-item"][data-code="FIELD_TYPE_MISMATCH"]');
  await expect(dateDiag).toBeVisible();
  await expect(dateDiag).toContainText('orderDate');
  await expect(dateDiag).toContainText('Date');

  // 5. 切回合法 5 条数据，但管理员将宿主预览策略切换为“严格模式”：含 {totalPage} 的模板在严格预览下被阻断
  await selectNaiveOption(page, 'designer-sample-select', '5 条');
  await selectNaiveOption(page, 'host-preview-policy-select', '预览校验：严格');
  await expect(page.getByTestId('designer-binding-mode')).toHaveAttribute('data-mode', 'strict');
  await page.getByTestId('designer-preview').click();
  await expect(designerViewer.getByTestId('viewer-sha')).toHaveCount(0);
  await expect(designerViewer.locator('[data-testid="diag-item"][data-severity="error"]')).toContainText('{totalPage}');

  // 恢复宿主设计预览策略为默认兼容模式，并发布当前带 {totalPage} 的 v1 模板
  await selectNaiveOption(page, 'host-preview-policy-select', '预览校验：兼容');
  await expect(page.getByTestId('designer-binding-mode')).toHaveAttribute('data-mode', 'compatible');
  await page.getByTestId('designer-publish').click();
  await expect(page.getByTestId('host-info')).toContainText('已发布 v1');

  // 6. 进入正式业务单据页“采购订单”（服务端始终强制 Strict 严格模式）：选择该 v1 模板生成 PDF 必须被阻断，不允许错误出件！
  await page.getByTestId('nav-order').click();
  const orderViewer = page.getByTestId('view-order').getByTestId('tenon-viewer');
  await selectNaiveOption(page, 'order-template-select', '严格校验与诊断样板');
  await page.getByTestId('order-generate').click();
  await expect(page.getByTestId('host-error')).toBeVisible();
  await expect(orderViewer.getByTestId('viewer-sha')).toHaveCount(0);
  await expect(orderViewer.getByTestId('viewer-download')).toBeDisabled();
  await expect(page.getByTestId('archive-confirm')).toBeDisabled();
  await expect(orderViewer.locator('[data-testid="diag-item"][data-severity="error"]')).toContainText('{totalPage}');

  // 7. 回到设计器将页脚 {totalPage} 修复为 {totalPages}，重新保存发布 v2，设计器预览与正式出件全部恢复正常且零诊断
  await page.getByTestId('nav-designer').click();
  await page.getByTestId('tab-structure').click();
  await page.getByTestId('tree-page').click();
  await page.getByTestId('prop-footer-right').fill('第 {page} / {totalPages} 页');
  await page.getByTestId('designer-preview').click();
  await expect(designerViewer.getByTestId('viewer-sha')).toBeVisible();
  await expect(designerViewer.locator('[data-testid="diag-item"]')).toHaveCount(0);

  await page.getByTestId('designer-publish').click();
  await expect(page.getByTestId('host-info')).toContainText('已发布 v2');

  await page.getByTestId('nav-order').click();
  await selectNaiveOption(page, 'order-template-select', '严格校验与诊断样板');
  await page.getByTestId('order-generate').click();
  await expect(orderViewer.getByTestId('viewer-version')).toContainText('v2');
  await expect(orderViewer.getByTestId('viewer-sha')).toBeVisible();
  await expect(orderViewer.locator('[data-testid="diag-item"]')).toHaveCount(0);
  await expect(orderViewer.getByTestId('viewer-download')).toBeEnabled();
});

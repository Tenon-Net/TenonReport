import { expect, test } from '@playwright/test';
import { readNaiveOptions, selectNaiveOption } from './helpers';

test('页眉页脚动态字段与页码绑定：光标处插入、多行换行、撤销重做、保存重开、切换数据预览及错误定位', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByTestId('tenon-designer')).toBeVisible();

  // 新建空白采购单模板
  await page.getByTestId('designer-create-trigger').click();
  await page.getByTestId('host-new-template-name').fill('动态页眉页脚样板');
  await page.getByTestId('designer-create-blank').click();
  await expect(page.getByTestId('designer-template-name')).toHaveText('动态页眉页脚样板');

  // 校验页眉字段下拉仅列出根级标量字段，不包含集合字段 items
  const rootFieldOptions = await readNaiveOptions(page, 'prop-header-insert-field');
  expect(rootFieldOptions.some((t) => t.includes('企业名称（companyName）'))).toBe(true);
  expect(rootFieldOptions.some((t) => t.includes('单号（orderNo）'))).toBe(true);
  expect(rootFieldOptions.some((t) => t.includes('版本号（documentRevision）'))).toBe(true);
  expect(rootFieldOptions.some((t) => t.includes('（items）'))).toBe(false);

  // 1. 页眉左侧：聚焦后从数据字典插入 {{companyName}}
  await page.getByTestId('prop-header-left').click();
  await expect(page.getByTestId('header-active-target')).toContainText('左侧');
  await selectNaiveOption(page, 'prop-header-insert-field', '企业名称（companyName）');
  await expect(page.getByTestId('prop-header-left')).toHaveValue('{{companyName}}');

  // 2. 页眉中间：手动编辑静态标题
  await page.getByTestId('prop-header-center').fill('设备物资采购单');

  // 3. 页眉右侧：在括号中间的光标位置插入字段，再补充第二行多行文本，并调整字号与高度
  const headerRight = page.getByTestId('prop-header-right');
  await headerRight.click();
  await headerRight.pressSequentially('文件编号：【】');
  await headerRight.press('ArrowLeft');
  await expect(page.getByTestId('header-active-target')).toContainText('右侧');
  await selectNaiveOption(page, 'prop-header-insert-field', '单号（orderNo）');
  await expect(headerRight).toHaveValue('文件编号：【{{orderNo}}】');

  await headerRight.press('End');
  await headerRight.press('Enter');
  await headerRight.pressSequentially('收货仓：');
  await selectNaiveOption(page, 'prop-header-insert-field', '收货仓库（warehouseName）');
  await expect(headerRight).toHaveValue('文件编号：【{{orderNo}}】\n收货仓：{{warehouseName}}');

  await page.getByTestId('prop-header-fontsize').fill('8');
  await page.getByTestId('prop-header-height').fill('13');

  // 4. 页脚左、中、右：混合插入业务字段与 {page} / {totalPages} 系统变量
  await page.getByTestId('prop-footer-left').click();
  await selectNaiveOption(page, 'prop-footer-insert-field', '密级（classification）');
  await expect(page.getByTestId('prop-footer-left')).toHaveValue('{{classification}}');

  const footerCenter = page.getByTestId('prop-footer-center');
  await footerCenter.click();
  await footerCenter.pressSequentially('第 ');
  await page.getByTestId('prop-footer-insert-page').click();
  await expect(footerCenter).toHaveValue('第 {page}');
  await footerCenter.pressSequentially(' 页，共 ');
  await page.getByTestId('prop-footer-insert-total').click();
  await expect(footerCenter).toHaveValue('第 {page} 页，共 {totalPages}');
  await footerCenter.pressSequentially(' 页');
  await expect(footerCenter).toHaveValue('第 {page} 页，共 {totalPages} 页');

  const footerRight = page.getByTestId('prop-footer-right');
  await footerRight.click();
  await footerRight.pressSequentially('版本：');
  await selectNaiveOption(page, 'prop-footer-insert-field', '版本号（documentRevision）');
  await expect(footerRight).toHaveValue('版本：{{documentRevision}}');

  await page.getByTestId('prop-footer-fontsize').fill('8');
  await page.getByTestId('prop-footer-height').fill('9');

  // 5. 验证页眉页脚编辑支持撤销与重做
  await page.getByTestId('prop-header-center').fill('临时修改标题');
  await expect(page.getByTestId('prop-header-center')).toHaveValue('临时修改标题');
  await page.getByTestId('designer-undo').click();
  await expect(page.getByTestId('prop-header-center')).toHaveValue('设备物资采购单');
  await page.getByTestId('designer-redo').click();
  await expect(page.getByTestId('prop-header-center')).toHaveValue('临时修改标题');
  await page.getByTestId('designer-undo').click();
  await expect(page.getByTestId('prop-header-center')).toHaveValue('设备物资采购单');

  // 添加正文标题与明细表，保存并刷新页面后重新打开验证持久化
  await page.getByTestId('tab-structure').click();
  await page.getByTestId('add-title').click();
  await page.getByTestId('prop-text').fill('{{companyName}}采购明细');
  await page.getByTestId('tab-fields').click();
  await page.getByTestId('add-collection-items').click();

  await page.getByTestId('designer-save').click();
  await expect(page.getByTestId('host-info')).toContainText('已保存草稿');

  await page.reload();
  await expect(page.getByTestId('tenon-designer')).toBeVisible();
  await selectNaiveOption(page, 'designer-template-select', '动态页眉页脚样板');
  await expect(page.getByTestId('designer-template-name')).toHaveText('动态页眉页脚样板');

  await expect(page.getByTestId('prop-header-left')).toHaveValue('{{companyName}}');
  await expect(page.getByTestId('prop-header-center')).toHaveValue('设备物资采购单');
  await expect(page.getByTestId('prop-header-right')).toHaveValue('文件编号：【{{orderNo}}】\n收货仓：{{warehouseName}}');
  await expect(page.getByTestId('prop-header-fontsize')).toHaveValue('8');
  await expect(page.getByTestId('prop-header-height')).toHaveValue('13');

  await expect(page.getByTestId('prop-footer-left')).toHaveValue('{{classification}}');
  await expect(page.getByTestId('prop-footer-center')).toHaveValue('第 {page} 页，共 {totalPages} 页');
  await expect(page.getByTestId('prop-footer-right')).toHaveValue('版本：{{documentRevision}}');
  await expect(page.getByTestId('prop-footer-fontsize')).toHaveValue('8');
  await expect(page.getByTestId('prop-footer-height')).toHaveValue('9');

  // 6. 分别使用 5 条（单页）与 91 条（多页）两份不同样例生成实际 PDF 预览
  const viewer = page.getByTestId('view-designer').getByTestId('tenon-viewer');
  await selectNaiveOption(page, 'designer-sample-select', '5 条');
  await page.getByTestId('designer-preview').click();
  const canvas = viewer.getByTestId('tenon-pdf-canvas');
  await expect(canvas).toHaveAttribute('data-rendered-page', '1', { timeout: 40_000 });
  await expect(viewer.locator('[data-testid="diag-item"]')).toHaveCount(0);
  const sha5 = await viewer.getByTestId('viewer-sha').innerText();

  await selectNaiveOption(page, 'designer-sample-select', '91 条');
  await page.getByTestId('designer-preview').click();
  await expect(viewer.getByTestId('viewer-sha')).not.toHaveText(sha5, { timeout: 40_000 });
  await expect(canvas).toHaveAttribute('data-rendered-page', '1', { timeout: 40_000 });
  await expect(viewer.locator('[data-testid="diag-item"]')).toHaveCount(0);

  // 7. 验证页脚字段失效时的错误诊断与点击定位回跳
  await page.getByTestId('prop-footer-right').fill('版本：{{invalidFooterField}}');
  // 故意先点击画布中的标题区块，使右侧属性面板离开“页面与页眉页脚”
  await page.locator('[data-kind="title"]').first().click();
  await expect(page.getByTestId('prop-section-footer')).toHaveCount(0);

  await page.getByTestId('designer-preview').click();
  const diagItem = viewer.locator('[data-testid="diag-item"]').first();
  await expect(diagItem).toBeVisible({ timeout: 20_000 });
  await expect(diagItem).toContainText('invalidFooterField');

  // 点击诊断条目，应自动切回页面与页眉页脚面板、高亮页脚右侧并聚焦对应编辑框
  await diagItem.click();
  await expect(page.getByTestId('prop-section-footer')).toBeVisible();
  await expect(page.getByTestId('band-field-page-footer-right')).toHaveClass(/has-error/);
  await expect(page.getByTestId('footer-active-target')).toContainText('右侧');
  await expect(page.getByTestId('prop-footer-right')).toBeFocused();
});

import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { expect, test, type Download, type Locator, type Page } from '@playwright/test';
import { readNaiveOptions, selectNaiveOption } from './helpers';

test.describe.configure({ mode: 'serial' });

let designedTemplateKey = '';

const sha256 = (buffer: Buffer): string => createHash('sha256').update(buffer).digest('hex');

async function downloadAndHash(page: Page, trigger: () => Promise<void>): Promise<string> {
  const [download] = (await Promise.all([page.waitForEvent('download'), trigger()])) as [Download, void];
  const path = await download.path();
  return sha256(readFileSync(path));
}

async function waitForPdfRendered(viewer: Locator, pageNumber = 1): Promise<void> {
  const canvas = viewer.getByTestId('tenon-pdf-canvas');
  await expect(canvas).toHaveAttribute('data-rendered-page', String(pageNumber), { timeout: 40_000 });
  const size = await canvas.evaluate((el) => ({ w: (el as HTMLCanvasElement).width, h: (el as HTMLCanvasElement).height }));
  expect(size.w).toBeGreaterThan(0);
  expect(size.h).toBeGreaterThan(0);
}

const designerViewer = (page: Page) => page.getByTestId('view-designer').getByTestId('tenon-viewer');

test.beforeEach(async ({ page }) => {
  await page.goto('/');
  await expect(page.getByTestId('tenon-designer')).toBeVisible();
});

test('从空白 A4 设计采购单，撤销重做，保存并刷新后重开', async ({ page }) => {
  await page.getByTestId('designer-create-trigger').click();
  await page.getByTestId('host-new-template-name').fill('E2E 采购单');
  await page.getByTestId('designer-create-blank').click();
  await expect(page.getByTestId('designer-template-name')).toHaveText('E2E 采购单');
  await expect(page.getByTestId('canvas-empty')).toBeVisible();
  designedTemplateKey = (await page.getByTestId('designer-template-select').getAttribute('data-value')) ?? '';
  expect(designedTemplateKey).toMatch(/^tpl-/);

  // 标题
  await page.getByTestId('tab-structure').click();
  await page.getByTestId('add-title').click();
  await page.getByTestId('prop-text').fill('E2E 采购订单');

  // 主表字段：单号、日期、供应商
  await page.getByTestId('tab-fields').click();
  await page.getByTestId('add-field-orderNo').click();
  await page.getByTestId('add-field-orderDate').click();
  await page.getByTestId('add-field-vendorName').click();

  // 由集合字段生成明细表，继承目录中的小数位
  await page.getByTestId('add-collection-items').click();
  await page.getByTestId('canvas-col-col-unitPrice').click();
  await expect(page.getByTestId('prop-col-decimals')).toHaveValue('2');
  await page.getByTestId('prop-col-width').fill('2.4');

  // 表尾合计：金额列绑定主表 totalAmount
  await page.getByTestId('summary-add').click();
  await selectNaiveOption(page, 'summary-0-col', '金额');
  await page.getByTestId('prop-summary-label').fill('总计');
  await selectNaiveOption(page, 'prop-summary-field', 'totalAmount');
  await page.getByTestId('prop-summary-prefix').fill('￥');
  await page.getByTestId('prop-summary-decimals').fill('2');

  // 签字区与页脚页码
  await page.getByTestId('tab-structure').click();
  await page.getByTestId('add-signature').click();
  await page.getByTestId('tree-page').click();
  await page.getByTestId('prop-footer-fill').click();
  await expect(page.getByTestId('canvas-footer')).toContainText('第 {page} / {totalPages} 页');

  // 撤销 / 重做
  const blocks = page.locator('[data-testid^="canvas-block-"]');
  await expect(blocks).toHaveCount(4);
  await page.getByTestId('add-paragraph').click();
  await expect(blocks).toHaveCount(5);
  await page.getByTestId('designer-undo').click();
  await expect(blocks).toHaveCount(4);
  await page.getByTestId('designer-redo').click();
  await expect(blocks).toHaveCount(5);
  await page.getByTestId('designer-undo').click();
  await expect(blocks).toHaveCount(4);

  // 保存并刷新重开
  await page.getByTestId('designer-save').click();
  await expect(page.getByTestId('host-info')).toContainText('已保存草稿');
  await expect(page.getByTestId('designer-revision')).toHaveAttribute('data-revision', '2');

  await page.reload();
  await expect(page.getByTestId('tenon-designer')).toBeVisible();
  await selectNaiveOption(page, 'designer-template-select', 'E2E 采购单');
  await expect(page.getByTestId('designer-template-name')).toHaveText('E2E 采购单');
  await expect(blocks).toHaveCount(4);
  await expect(page.getByTestId('canvas-col-col-unitPrice')).toHaveAttribute('data-width-weight', '2.4');
  await page.getByTestId('canvas-col-col-unitPrice').click();
  await expect(page.getByTestId('prop-col-width')).toHaveValue('2.4');
  await expect(page.getByTestId('prop-col-decimals')).toHaveValue('2');
  await expect(page.getByTestId('canvas-footer')).toContainText('第 {page} / {totalPages} 页');
});

test('5 条与 91 条预览、分屏/预览切换、旧结果阻断、下载字节与指纹一致', async ({ page }) => {
  await selectNaiveOption(page, 'designer-template-select', 'E2E 采购单');
  await expect(page.getByTestId('designer-template-name')).toHaveText('E2E 采购单');
  const viewer = designerViewer(page);

  await selectNaiveOption(page, 'designer-sample-select', '5 条');
  await page.getByTestId('designer-preview').click();
  // 生成样张后自动切入分屏模式并展示右侧 PDF 预览
  await expect(page.getByTestId('designer-preview-pane')).toBeVisible();
  await expect(viewer.getByTestId('viewer-pagecount')).toHaveText('共 1 页');
  await waitForPdfRendered(viewer, 1);

  // 切换到纯预览全屏模式后再切回分屏
  await page.getByTestId('mode-preview').click();
  await expect(page.getByTestId('designer-canvas')).toBeHidden();
  await page.getByTestId('mode-split').click();
  await expect(page.getByTestId('designer-canvas')).toBeVisible();

  await selectNaiveOption(page, 'designer-sample-select', '91 条');
  await page.getByTestId('designer-preview').click();
  await expect(viewer.getByTestId('viewer-pagecount')).toHaveText(/共 [3-9] 页/);
  await waitForPdfRendered(viewer, 1);
  await viewer.getByTestId('viewer-next').click();
  await expect(viewer.getByTestId('viewer-page-info')).toHaveAttribute('data-current', '2');
  await waitForPdfRendered(viewer, 2);

  // 改列宽但未重新生成：分屏右侧实时出现旧结果提示并阻断打印与下载
  await page.getByTestId('canvas-col-col-unitPrice').click();
  await page.getByTestId('prop-col-width').fill('1.1');
  await expect(viewer.getByTestId('viewer-stale-banner')).toBeVisible();
  await expect(viewer.getByTestId('viewer-download')).toBeDisabled();
  await expect(viewer.getByTestId('viewer-print')).toBeDisabled();

  // 重新生成后恢复，下载的字节指纹必须与展示的制品指纹一致
  await page.getByTestId('designer-preview').click();
  await expect(viewer.getByTestId('viewer-stale-banner')).toBeHidden();
  await expect(viewer.getByTestId('viewer-download')).toBeEnabled();
  await waitForPdfRendered(viewer, 1);
  const shown = await viewer.getByTestId('viewer-sha').getAttribute('data-sha256');
  expect(shown).toMatch(/^[0-9a-f]{64}$/);
  const downloaded = await downloadAndHash(page, () => viewer.getByTestId('viewer-download').click());
  expect(downloaded).toBe(shown);
});

test('缺必填字段定位到列，修复后重新生成并发布版本', async ({ page }) => {
  await selectNaiveOption(page, 'designer-template-select', 'E2E 采购单');
  await expect(page.getByTestId('designer-template-name')).toHaveText('E2E 采购单');
  const viewer = designerViewer(page);

  await selectNaiveOption(page, 'designer-sample-select', '缺少数量');
  await page.getByTestId('designer-preview').click();
  await expect(page.getByTestId('host-error')).toBeVisible();
  const item = viewer.locator('[data-testid="diag-item"][data-code="MISSING_REQUIRED_FIELD"]');
  await expect(item).toBeVisible();
  await expect(item).toHaveAttribute('data-column-id', 'col-quantity');

  await item.click();
  const columnProps = page.getByTestId('column-properties');
  await expect(columnProps).toBeVisible();
  await expect(columnProps).toHaveAttribute('data-column-id', 'col-quantity');
  await expect(page.getByTestId('prop-col-field')).toHaveAttribute('data-value', 'quantity');
  await expect(page.getByTestId('canvas-col-col-quantity')).toHaveClass(/has-error/);

  await selectNaiveOption(page, 'designer-sample-select', '5 条');
  await page.getByTestId('designer-preview').click();
  await expect(viewer.getByTestId('viewer-pagecount')).toHaveText('共 1 页');
  await expect(viewer.getByTestId('viewer-diagnostics')).toHaveCount(0);
  await expect(page.getByTestId('host-error')).toBeHidden();

  await page.getByTestId('designer-publish').click();
  await expect(page.getByTestId('host-info')).toContainText('已发布 v1');
  await expect(page.getByTestId('designer-published')).toContainText('v1');
});

test('业务详情页出件、历史归档不可变与宿主权限拒绝', async ({ page }) => {
  await page.getByTestId('nav-order').click();
  const viewer = page.getByTestId('view-order').getByTestId('tenon-viewer');

  await page.getByTestId('order-generate').click();
  await expect(viewer.getByTestId('viewer-version')).toContainText('v1');
  await waitForPdfRendered(viewer, 1);

  // 出件条件变化 → 旧结果提示并阻断归档，改回后恢复
  await page.getByTestId('order-purpose-note').fill('改了用途但还没重新生成');
  await expect(viewer.getByTestId('viewer-stale-banner')).toBeVisible();
  await expect(page.getByTestId('archive-confirm')).toBeDisabled();
  await page.getByTestId('order-purpose-note').fill('月度对账');
  await expect(viewer.getByTestId('viewer-stale-banner')).toBeHidden();

  // 正式归档 v1
  await page.getByTestId('archive-confirm').click();
  await expect(page.getByTestId('archive-message')).toContainText('已归档');
  const row = page.getByTestId('archive-row');
  await expect(row).toHaveCount(1);
  const v1Sha = (await row.getAttribute('data-sha256')) as string;
  const archiveId = (await row.getAttribute('data-archive-id')) as string;
  expect(v1Sha).toMatch(/^[0-9a-f]{64}$/);
  expect(await row.getAttribute('data-version')).toBe('v1');

  // 回到设计器，修改标题并发布 v2
  await page.getByTestId('nav-designer').click();
  await selectNaiveOption(page, 'designer-template-select', '标准采购订单');
  await expect(page.getByTestId('designer-template-name')).toHaveText('标准采购订单');
  await page.getByTestId('tab-structure').click();
  await page.getByTestId('tree-block-blk-title').click();
  await page.getByTestId('prop-text').fill('采购订单（第二版）');
  await page.getByTestId('designer-publish').click();
  await expect(page.getByTestId('host-info')).toContainText('已发布 v2');

  // 重新出件：版本与指纹已变化；历史归档字节保持 v1 不变
  await page.getByTestId('nav-order').click();
  await page.getByTestId('order-generate').click();
  await expect(viewer.getByTestId('viewer-version')).toContainText('v2');
  const v2Sha = await viewer.getByTestId('viewer-sha').getAttribute('data-sha256');
  expect(v2Sha).not.toBe(v1Sha);
  await expect(page.getByTestId('archive-row')).toHaveCount(1);

  const archived = await downloadAndHash(page, () => page.getByTestId(`archive-download-${archiveId}`).click());
  expect(archived).toBe(v1Sha);

  // 业务用户没有模板编辑权，列表中不应看到受限单据元数据，直接请求受限单据接口返回 403
  await selectNaiveOption(page, 'host-role-select', '业务操作员');
  await page.getByTestId('nav-designer').click();
  await expect(page.getByTestId('designer-no-permission')).toBeVisible();
  await page.getByTestId('nav-order').click();
  await expect(page.getByTestId('order-select')).toHaveAttribute('data-option-count', '2');
  const bizOrderOptions = await readNaiveOptions(page, 'order-select');
  expect(bizOrderOptions.join(' ')).not.toContain('PO-RESTRICTED-999');

  const renderDenied = await page.request.post('http://127.0.0.1:5189/api/orders/PO-RESTRICTED-999/render', {
    headers: { 'X-Demo-Role': 'business-user' },
    data: { templateKey: 'purchase-order-default' },
  });
  expect(renderDenied.status()).toBe(403);
  const renderDeniedBody = await renderDenied.json();
  expect(renderDeniedBody.error.code).toBe('FORBIDDEN');

  const archivesDenied = await page.request.get('http://127.0.0.1:5189/api/orders/PO-RESTRICTED-999/archives', {
    headers: { 'X-Demo-Role': 'business-user' },
  });
  expect(archivesDenied.status()).toBe(403);
  const archivesDeniedBody = await archivesDenied.json();
  expect(archivesDeniedBody.error.code).toBe('FORBIDDEN');

  // 浏览器延迟回包注入：慢速 admin 列表请求晚于快速 business-user 返回时，绝不能覆盖降级后的受限过滤列表
  let releaseAdminOrders: (() => void) | null = null;
  let adminOrdersIntercepted!: () => void;
  const adminOrdersStarted = new Promise<void>((resolve) => {
    adminOrdersIntercepted = resolve;
  });
  await page.route('**/api/orders', async (route) => {
    const roleHeader = route.request().headers()['x-demo-role'];
    if (roleHeader === 'admin' && releaseAdminOrders === null) {
      let release!: () => void;
      const gate = new Promise<void>((resolve) => {
        release = resolve;
      });
      releaseAdminOrders = release;
      adminOrdersIntercepted();
      await gate;
    }
    await route.continue();
  });

  const adminOrdersResponse = page.waitForResponse(
    (resp) => resp.url().includes('/api/orders') && resp.request().headers()['x-demo-role'] === 'admin',
  );
  await selectNaiveOption(page, 'host-role-select', '管理员');
  await adminOrdersStarted;
  await selectNaiveOption(page, 'host-role-select', '业务操作员');
  await expect(page.getByTestId('order-select')).toHaveAttribute('data-option-count', '2');

  releaseAdminOrders!();
  const delayedAdminResp = await adminOrdersResponse;
  expect(delayedAdminResp.status()).toBe(200);
  await page.evaluate(() => new Promise<void>((resolve) => requestAnimationFrame(() => resolve())));
  await expect(page.getByTestId('order-select')).toHaveAttribute('data-option-count', '2');
  const afterDelayedOptions = await readNaiveOptions(page, 'order-select');
  expect(afterDelayedOptions.join(' ')).not.toContain('PO-RESTRICTED-999');
  await page.unroute('**/api/orders');
});

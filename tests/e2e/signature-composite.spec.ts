import { expect, test } from '@playwright/test';
import { selectNaiveOption } from './helpers';

test('组合签署区与多人集合配置：编辑、保存、刷新重开并生成预览', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByTestId('tenon-designer')).toBeVisible();

  // 切换到巡检目录以使用包含 reviewers 集合字段的目录与样例
  await selectNaiveOption(page, 'host-catalog-select', '巡检报告');
  await expect(page.getByTestId('field-zones')).toBeVisible();

  // 新建空白模板
  await page.getByTestId('designer-create-trigger').click();
  await page.getByTestId('host-new-template-name').fill('组合签署样板');
  await page.getByTestId('designer-create-blank').click();
  await expect(page.getByTestId('designer-template-name')).toHaveText('组合签署样板');

  // 添加签字区区块
  await page.getByTestId('tab-structure').click();
  await page.getByTestId('add-signature').click();

  // 切换为左右组合栏并设置左右宽权重及顶部签署声明
  await selectNaiveOption(page, 'prop-sig-layout-mode', '左右组合栏');
  await page.getByTestId('prop-sig-left-weight').fill('6');
  await page.getByTestId('prop-sig-right-weight').fill('4');
  await page.getByTestId('prop-sig-header-text').fill('签署声明：核对信息无误后完成签署。');

  // 获取 3 个默认签字格的 slotId
  const slotCards = page.getByTestId('designer-properties').locator('.sub-card');
  await expect(slotCards).toHaveCount(3);
  const slot0Id = ((await slotCards.nth(0).getAttribute('data-testid')) ?? '').replace('slot-', '');
  const slot1Id = ((await slotCards.nth(1).getAttribute('data-testid')) ?? '').replace('slot-', '');
  const slot2Id = ((await slotCards.nth(2).getAttribute('data-testid')) ?? '').replace('slot-', '');
  expect(slot0Id).toBeTruthy();
  expect(slot1Id).toBeTruthy();
  expect(slot2Id).toBeTruthy();

  // 槽位 0：顶部通栏手签留白
  await page.getByTestId(`slot-${slot0Id}-role`).fill('顶部总签署');
  await selectNaiveOption(page, `slot-${slot0Id}-placement`, '顶部通栏');
  await page.getByTestId(`slot-${slot0Id}-blank-hint`).fill('（待顶部手签）');

  // 槽位 1：左栏多人集合签署（绑定 reviewers 集合，含姓名/部门/日期）
  await page.getByTestId(`slot-${slot1Id}-role`).fill('会签审批');
  await selectNaiveOption(page, `slot-${slot1Id}-placement`, '左栏');
  await selectNaiveOption(page, `slot-${slot1Id}-mode`, '多人记录集合');
  await selectNaiveOption(page, `slot-${slot1Id}-entries-field`, '会签审批记录');

  // 槽位 2：右栏外部手签留白
  await page.getByTestId(`slot-${slot2Id}-role`).fill('协作方手签');
  await selectNaiveOption(page, `slot-${slot2Id}-placement`, '右栏');
  await page.getByTestId(`slot-${slot2Id}-blank-hint`).fill('（待外部书面签署）');

  // 保存草稿
  await page.getByTestId('designer-save').click();
  await expect(page.getByTestId('host-info')).toContainText('已保存草稿');

  // 刷新页面并重新打开，验证配置完整持久还原
  await page.reload();
  await expect(page.getByTestId('tenon-designer')).toBeVisible();
  await selectNaiveOption(page, 'designer-template-select', '组合签署样板');
  await expect(page.getByTestId('designer-template-name')).toHaveText('组合签署样板');

  await page.locator('[data-kind="signatureGrid"]').first().click();
  await expect(page.getByTestId('prop-sig-layout-mode')).toHaveAttribute('data-value', 'splitColumns');
  await expect(page.getByTestId('prop-sig-left-weight')).toHaveValue('6');
  await expect(page.getByTestId('prop-sig-right-weight')).toHaveValue('4');
  await expect(page.getByTestId('prop-sig-header-text')).toHaveValue('签署声明：核对信息无误后完成签署。');

  await expect(page.getByTestId(`slot-${slot0Id}-placement`)).toHaveAttribute('data-value', 'top');
  await expect(page.getByTestId(`slot-${slot0Id}-blank-hint`)).toHaveValue('（待顶部手签）');

  await expect(page.getByTestId(`slot-${slot1Id}-placement`)).toHaveAttribute('data-value', 'left');
  await expect(page.getByTestId(`slot-${slot1Id}-mode`)).toHaveAttribute('data-value', 'collection');
  await expect(page.getByTestId(`slot-${slot1Id}-entries-field`)).toHaveAttribute('data-value', 'reviewers');
  await expect(page.getByTestId(`slot-${slot1Id}-entry-dept`)).toHaveAttribute('data-value', 'department');

  await expect(page.getByTestId(`slot-${slot2Id}-placement`)).toHaveAttribute('data-value', 'right');
  await expect(page.getByTestId(`slot-${slot2Id}-blank-hint`)).toHaveValue('（待外部书面签署）');

  // 生成预览并验证 PDF 成功渲染且无错误诊断
  await page.getByTestId('designer-preview').click();
  const viewer = page.getByTestId('view-designer').getByTestId('tenon-viewer');
  await expect(viewer.getByTestId('viewer-sha')).toBeVisible();
  const canvas = viewer.getByTestId('tenon-pdf-canvas');
  await expect(canvas).toHaveAttribute('data-rendered-page', '1', { timeout: 40_000 });
  const size = await canvas.evaluate((el: HTMLCanvasElement) => ({ w: el.width, h: el.height }));
  expect(size.w).toBeGreaterThan(0);
  expect(size.h).toBeGreaterThan(0);
  await expect(viewer.locator('[data-testid="diag-item"]')).toHaveCount(0);
});

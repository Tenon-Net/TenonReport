import { cloneDeep } from './history';
import type {
  BarcodeBlock,
  CheckGroupBlock,
  DataCatalog,
  FieldDescriptor,
  FieldGridBlock,
  GroupBlock,
  ImageBlock,
  PageSettings,
  ParagraphBlock,
  ReportBlock,
  ReportTemplate,
  SignatureGridBlock,
  TableBlock,
  TableColumn,
  TitleBlock,
} from './types';

/** 通用纸张尺寸预设定义（尺寸单位均为毫米 mm）。 */
export interface PageSizePreset {
  /** 预设唯一键。 */
  key: string;
  /** 下拉菜单完整显示文本。 */
  label: string;
  /** 紧凑按钮或标签短文本。 */
  shortLabel: string;
  /** 纸张宽度（mm）。 */
  widthMm: number;
  /** 纸张高度（mm）。 */
  heightMm: number;
  /** 可选推荐单侧边距上限（mm），应用预设时若当前边距超过该值将被截断至该上限。 */
  recommendedMarginMm?: number;
}

/** 内置通用纸张规格预设列表（A4 / A5 / B5 / 常见卡片尺寸）。 */
export const PAGE_SIZE_PRESETS: readonly PageSizePreset[] = [
  { key: 'a4', label: 'A4（210 × 297 mm）', shortLabel: 'A4', widthMm: 210, heightMm: 297 },
  { key: 'a5', label: 'A5（148 × 210 mm）', shortLabel: 'A5', widthMm: 148, heightMm: 210, recommendedMarginMm: 10 },
  { key: 'b5', label: 'B5（176 × 250 mm）', shortLabel: 'B5', widthMm: 176, heightMm: 250, recommendedMarginMm: 12 },
  { key: 'card-100x100', label: '方卡（100 × 100 mm）', shortLabel: '100×100', widthMm: 100, heightMm: 100, recommendedMarginMm: 6 },
  { key: 'card-100x150', label: '单据卡（100 × 150 mm）', shortLabel: '100×150', widthMm: 100, heightMm: 150, recommendedMarginMm: 6 },
  { key: 'card-80x60', label: '短票（80 × 60 mm）', shortLabel: '80×60', widthMm: 80, heightMm: 60, recommendedMarginMm: 4 },
];

/** 根据当前页面宽高匹配内置预设键；无匹配项时返回 `'custom'`。 */
export function detectPageSizePresetKey(page: Pick<PageSettings, 'widthMm' | 'heightMm'>): string {
  const matched = PAGE_SIZE_PRESETS.find(
    (p) => Math.abs(p.widthMm - page.widthMm) < 0.05 && Math.abs(p.heightMm - page.heightMm) < 0.05,
  );
  return matched ? matched.key : 'custom';
}

/** 应用通用纸张尺寸预设；当预设定义了 `recommendedMarginMm` 时，将四周边距按该值作为上限截断收敛。 */
export function applyPageSizePreset(page: PageSettings, presetKey: string): PageSettings {
  const preset = PAGE_SIZE_PRESETS.find((p) => p.key === presetKey);
  if (!preset) {
    return { ...page };
  }

  const next: PageSettings = {
    ...page,
    widthMm: preset.widthMm,
    heightMm: preset.heightMm,
  };

  if (preset.recommendedMarginMm !== undefined) {
    const cap = preset.recommendedMarginMm;
    if (next.marginTopMm > cap) next.marginTopMm = cap;
    if (next.marginRightMm > cap) next.marginRightMm = cap;
    if (next.marginBottomMm > cap) next.marginBottomMm = cap;
    if (next.marginLeftMm > cap) next.marginLeftMm = cap;
  }

  return next;
}

let counter = 0;

/** 生成稳定且在同一模板内唯一的标识（blockId / columnId / itemId / slotId）。 */
export function newId(prefix: string): string {
  counter += 1;
  const random = Math.random().toString(36).slice(2, 7);
  return `${prefix}-${random}${counter.toString(36)}`;
}

/** 创建一个带默认 A4 纵向边距的空白报表模板。 */
export function createBlankA4Template(templateKey: string, name: string, fontKey = 'default-cjk'): ReportTemplate {
  return {
    schemaVersion: '1.0',
    templateKey,
    name,
    page: {
      widthMm: 210,
      heightMm: 297,
      orientation: 'portrait',
      marginTopMm: 14,
      marginRightMm: 14,
      marginBottomMm: 16,
      marginLeftMm: 14,
      fontKey,
    },
    blocks: [],
  };
}

/** 创建一个默认居中的标题区块。 */
export function createTitleBlock(text = '报表标题'): TitleBlock {
  return {
    kind: 'title',
    blockId: newId('blk-title'),
    label: '标题',
    textTemplate: text,
    fontSizePt: 16,
    bold: true,
    align: 'center',
    keepWithNext: true,
  };
}

/** 创建一个支持占位符与自动折行的段落区块。 */
export function createParagraphBlock(text = '在此输入段落，可用 {{字段标识}} 插入字段值。'): ParagraphBlock {
  return {
    kind: 'paragraph',
    blockId: newId('blk-para'),
    label: '段落',
    textTemplate: text,
    fontSizePt: 10,
    lineHeightMultiplier: 1.4,
    keepWithNext: false,
  };
}

/** 创建一个默认两列的主表字段网格区块。 */
export function createFieldGridBlock(): FieldGridBlock {
  return {
    kind: 'fieldGrid',
    blockId: newId('blk-fields'),
    label: '主表字段',
    columns: 2,
    items: [],
  };
}

/** 创建一个默认三列不可拆分的签字区区块。 */
export function createSignatureGridBlock(): SignatureGridBlock {
  return {
    kind: 'signatureGrid',
    blockId: newId('blk-sign'),
    label: '签字区',
    columns: 3,
    keepTogether: 'required',
    slots: [
      { slotId: newId('sig'), roleTitle: '经办', minHeightMm: 24 },
      { slotId: newId('sig'), roleTitle: '复核', minHeightMm: 24 },
      { slotId: newId('sig'), roleTitle: '审批', minHeightMm: 24 },
    ],
  };
}

/** 创建一个包含顶部通栏与左右分栏的组合签字区区块。 */
export function createSplitSignatureGridBlock(): SignatureGridBlock {
  return {
    kind: 'signatureGrid',
    blockId: newId('blk-sign'),
    label: '组合签字区',
    columns: 2,
    keepTogether: 'required',
    layoutMode: 'splitColumns',
    headerTextTemplate: '签署声明：请核对文件内容无误后完成签署。',
    leftColumnWeight: 6,
    rightColumnWeight: 4,
    leftColumns: 1,
    rightColumns: 1,
    slots: [
      { slotId: newId('sig-top'), roleTitle: '核准人', placement: 'top', minHeightMm: 20 },
      { slotId: newId('sig-l1'), roleTitle: '内部拟制', placement: 'left', minHeightMm: 18 },
      { slotId: newId('sig-l2'), roleTitle: '内部审核', placement: 'left', minHeightMm: 18 },
      { slotId: newId('sig-r1'), roleTitle: '协作方签署', placement: 'right', minHeightMm: 24 },
    ],
  };
}

/** 创建一个受控静态图片区块。 */
export function createImageBlock(resourceKey = 'diagram-key'): ImageBlock {
  return {
    kind: 'image',
    blockId: newId('blk-img'),
    label: '图片',
    resourceKey,
    widthMm: 60,
    heightMm: 30,
    align: 'center',
    required: true,
    captionFontSizePt: 8.5,
  };
}

/** 创建一个 Code 128 一维矢量条码区块。 */
export function createBarcodeBlock(fieldKey = ''): BarcodeBlock {
  const trimmed = fieldKey.trim();
  return {
    kind: 'barcode',
    blockId: newId('blk-barcode'),
    label: '一维条码',
    symbology: 'code128',
    ...(trimmed ? { fieldKey: trimmed } : { valueTemplate: 'CODE-128-0001' }),
    widthMm: 60,
    heightMm: 18,
    align: 'center',
    required: true,
    showValueText: true,
    valueFontSizePt: 8.5,
    captionFontSizePt: 8.5,
  };
}

/** 创建一个 QR 二维矢量码区块。 */
export function createQrCodeBlock(fieldKey = ''): BarcodeBlock {
  const trimmed = fieldKey.trim();
  return {
    kind: 'barcode',
    blockId: newId('blk-qrcode'),
    label: '二维码',
    symbology: 'qrCode',
    ...(trimmed ? { fieldKey: trimmed } : { valueTemplate: 'QR-SAMPLE-0001' }),
    widthMm: 28,
    heightMm: 28,
    align: 'center',
    required: true,
    showValueText: false,
    valueFontSizePt: 8,
    qrEccLevel: 'm',
    captionFontSizePt: 8.5,
  };
}

/** 创建一个矢量勾选组区块。 */
export function createCheckGroupBlock(fieldKey = ''): CheckGroupBlock {
  return {
    kind: 'checkGroup',
    blockId: newId('blk-check'),
    label: '勾选组',
    fieldKey,
    columns: 3,
    fontSizePt: 9.5,
    required: false,
    options: [
      { optionKey: 'opt-a', label: '选项甲' },
      { optionKey: 'opt-b', label: '选项乙' },
    ],
  };
}

/** 由目录中的集合字段生成分组区块：默认带上分组头，若含子集合则自动生成内嵌明细表。 */
export function createGroupFromCollection(collection: FieldDescriptor): GroupBlock {
  const childrenFields = collection.children ?? [];
  const titleField = childrenFields.find((c) => c.dataType === 'string');
  const nestedCollection = childrenFields.find((c) => c.dataType === 'collection');
  const childBlocks: ReportBlock[] = [];
  if (nestedCollection) {
    childBlocks.push(createTableFromCollection(nestedCollection));
  } else {
    childBlocks.push(createParagraphBlock(titleField ? `{{${titleField.fieldKey}}}` : '分组内容'));
  }

  return {
    kind: 'group',
    blockId: newId('blk-group'),
    label: `${collection.label}分组`,
    datasetKey: collection.fieldKey,
    ...(titleField ? { groupKeyField: titleField.fieldKey } : {}),
    headerTemplate: titleField ? `第 {{@groupNumber}} 组 · {{${titleField.fieldKey}}}` : `第 {{@groupNumber}} 组`,
    keepHeaderWithFirstChild: true,
    repeatHeaderOnPages: true,
    continuationSuffix: '（续）',
    emptyText: '暂无分组数据',
    children: childBlocks,
  };
}

/** 由目录中的集合子字段创建明细表列定义。 */
export function createColumnFromField(field: FieldDescriptor): TableColumn {
  const isNumber = field.dataType === 'number';
  const decimals = field.decimals;
  return {
    columnId: `col-${field.fieldKey}`,
    headerText: field.label,
    fieldKey: field.fieldKey,
    widthWeight: isNumber ? 1.2 : 2,
    align: isNumber ? 'right' : 'left',
    required: field.required,
    allowRowSplit: false,
    ...(isNumber && decimals !== undefined
      ? { format: { decimals, useGrouping: decimals > 0 } }
      : {}),
  };
}

/** 创建绑定系统行号 `@rowNumber` 的序号列定义。 */
export function createRowNumberColumn(): TableColumn {
  return {
    columnId: 'col-seq',
    headerText: '序号',
    fieldKey: '@rowNumber',
    widthWeight: 0.8,
    align: 'center',
    required: false,
    allowRowSplit: false,
  };
}

/** 由目录中的集合字段生成明细表：序号列 + 各子字段列，数值列继承目录声明的小数位。 */
export function createTableFromCollection(collection: FieldDescriptor): TableBlock {
  const children = collection.children ?? [];
  const columns = [createRowNumberColumn(), ...children.map(createColumnFromField)];
  const rowKeyField = children.find((c) => c.required && c.dataType === 'string')?.fieldKey;
  return {
    kind: 'table',
    blockId: newId('blk-table'),
    label: collection.label,
    datasetKey: collection.fieldKey,
    ...(rowKeyField ? { rowKeyField } : {}),
    showRowNumber: true,
    repeatHeaderOnPages: true,
    keepHeaderWithFirstRow: true,
    emptyText: '暂无明细数据',
    columns,
    summaryCells: [],
  };
}

/** 把一个标量字段加入主表：优先加入当前选中的 fieldGrid，否则新建一个。 */
export function addScalarFieldToTemplate(
  template: ReportTemplate,
  field: FieldDescriptor,
  selectedBlockId: string | null,
): { template: ReportTemplate; blockId: string } {
  const next = cloneDeep(template);
  let grid = next.blocks.find((b): b is FieldGridBlock => b.kind === 'fieldGrid' && b.blockId === selectedBlockId);
  if (!grid) {
    grid = createFieldGridBlock();
    next.blocks.push(grid);
  }

  const decimals = field.dataType === 'number' ? field.decimals : undefined;
  grid.items.push({
    itemId: newId('fg'),
    label: field.label,
    fieldKey: field.fieldKey,
    required: field.required,
    ...(decimals !== undefined ? { format: { decimals, useGrouping: decimals > 0 } } : {}),
  });
  return { template: next, blockId: grid.blockId };
}

/** 在数组内将指定下标元素向前（-1）或向后（+1）移动一位；越界时返回 `false`。 */
export function moveItem<T>(items: T[], index: number, delta: -1 | 1): boolean {
  const target = index + delta;
  if (index < 0 || index >= items.length || target < 0 || target >= items.length) {
    return false;
  }

  const [moved] = items.splice(index, 1);
  items.splice(target, 0, moved as T);
  return true;
}

/** 区块在模板树（含嵌套分组）中的定位信息。 */
export interface BlockLocation {
  block: ReportBlock;
  siblings: ReportBlock[];
  index: number;
  ancestorGroups: GroupBlock[];
}

/** 递归查找指定 `blockId` 在区块树中的位置及其祖先分组链。 */
export function findBlockLocation(
  blocks: ReportBlock[],
  blockId: string | null,
  ancestors: GroupBlock[] = [],
): BlockLocation | undefined {
  if (!blockId) {
    return undefined;
  }

  for (let i = 0; i < blocks.length; i += 1) {
    const block = blocks[i]!;
    if (block.blockId === blockId) {
      return { block, siblings: blocks, index: i, ancestorGroups: ancestors };
    }

    if (block.kind === 'group') {
      const found = findBlockLocation(block.children, blockId, [...ancestors, block]);
      if (found) {
        return found;
      }
    }
  }

  return undefined;
}

/** 在模板中按 `blockId` 查找对应区块。 */
export function findBlock(template: ReportTemplate, blockId: string | null): ReportBlock | undefined {
  return findBlockLocation(template.blocks, blockId)?.block;
}

/** 按所属分组链解析某区块在目录中的当前字段集合（用于分组内子区块绑定字段与子集合）。 */
export function resolveScopedCatalogFields(
  catalog: DataCatalog,
  ancestorGroups: GroupBlock[],
): FieldDescriptor[] {
  let fields = catalog.fields;
  for (const group of ancestorGroups) {
    const dataset = fields.find((f) => f.fieldKey === group.datasetKey && f.dataType === 'collection');
    fields = dataset?.children ?? [];
  }

  return fields;
}

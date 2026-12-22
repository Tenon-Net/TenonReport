export type PageOrientation = 'portrait' | 'landscape';
export type TextAlign = 'left' | 'center' | 'right';
export type KeepTogetherMode = 'auto' | 'required';
export type SignatureLayoutMode = 'grid' | 'splitColumns';
export type SignatureSlotPlacement = 'auto' | 'top' | 'left' | 'right';
export type BarcodeSymbology = 'code128' | 'qrCode';
export type QrErrorCorrectionLevel = 'l' | 'm' | 'q' | 'h';
export type DiagnosticSeverity = 'warning' | 'error';
export type RenderStage = 'schema' | 'binding' | 'shaping' | 'pagination' | 'rendering';
export type BindingMode = 'compatible' | 'strict';

/** 宿主受控的数据绑定校验选项。 */
export interface BindingOptions {
  /** 绑定校验策略：设计态建议 `compatible`，正式出件建议 `strict`。 */
  mode?: BindingMode;
}

/** 逐页文字水印选项；启用或关闭不影响正文分页与总页数。 */
export interface PageWatermarkOptions {
  /** 水印文本内容，支持多行换行。 */
  text: string;
  /** 字号（pt）。 */
  fontSizePt?: number;
  /** 旋转角度（度）。 */
  angleDegrees?: number;
  /** 不透明度，合法范围 `(0, 1]`。 */
  opacity?: number;
  /** 十六进制颜色字符串。 */
  colorHex?: string;
  /** 是否纵向三段平铺绘制。 */
  repeatTile?: boolean;
}

/** 渲染诊断稳定错误码。 */
export type DiagnosticCode =
  | 'INVALID_SCHEMA'
  | 'MISSING_REQUIRED_FIELD'
  | 'FIELD_TYPE_MISMATCH'
  | 'MISSING_FONT_GLYPH'
  | 'BLOCK_OVERFLOW_PAGE'
  | 'RESOURCE_NOT_AUTHORIZED'
  | 'FONT_NOT_REGISTERED'
  | 'UNDEFINED_FIELD';

/** 字段值显示格式选项。 */
export interface FieldFormatOptions {
  /** 保留小数位数。 */
  decimals?: number;
  /** 是否使用千分位分隔符。 */
  useGrouping?: boolean;
  /** 可选前缀文本（如货币符号）。 */
  prefix?: string;
  /** 可选后缀单位文本。 */
  unit?: string;
}

/** 纸张尺寸、方向、边距与默认字体配置（长度单位均为毫米 mm）。 */
export interface PageSettings {
  /** 纸张宽度（mm），受控范围 20 ~ 2000。 */
  widthMm: number;
  /** 纸张高度（mm），受控范围 20 ~ 2000。 */
  heightMm: number;
  /** 纸张排布方向。 */
  orientation: PageOrientation;
  /** 上边距（mm）。 */
  marginTopMm: number;
  /** 右边距（mm）。 */
  marginRightMm: number;
  /** 下边距（mm）。 */
  marginBottomMm: number;
  /** 左边距（mm）。 */
  marginLeftMm: number;
  /** 逻辑字体键。 */
  fontKey: string;
}

/** 页眉或页脚三栏区域配置，支持根级字段占位符及 `{page}` / `{totalPages}`。 */
export interface HeaderFooterBand {
  /** 左侧文本模板。 */
  leftText?: string;
  /** 中间文本模板。 */
  centerText?: string;
  /** 右侧文本模板。 */
  rightText?: string;
  /** 字号（pt）。 */
  fontSizePt?: number;
  /** 预留区域高度（mm）。 */
  heightMm?: number;
}

/** 所有报表区块的公共基础字段。 */
export interface ReportBlockBase {
  /** 模板内唯一且稳定的区块标识。 */
  blockId: string;
  /** 设计器与诊断提示中的展示名称。 */
  label: string;
}

/** 标题区块。 */
export interface TitleBlock extends ReportBlockBase {
  kind: 'title';
  /** 标题文本模板，支持 `{{fieldKey}}` 占位符。 */
  textTemplate: string;
  /** 字号（pt）。 */
  fontSizePt: number;
  /** 预留粗体标志（当前引擎禁用伪粗体以避免 PDF Type3 降级）。 */
  bold: boolean;
  /** 水平对齐方式。 */
  align: TextAlign;
  /** 是否与下方区块首段保持同页。 */
  keepWithNext: boolean;
}

/** 多行段落区块。 */
export interface ParagraphBlock extends ReportBlockBase {
  kind: 'paragraph';
  /** 段落文本模板，支持 `{{fieldKey}}` 占位符。 */
  textTemplate: string;
  /** 字号（pt）。 */
  fontSizePt: number;
  /** 行高倍率。 */
  lineHeightMultiplier: number;
  /** 是否尽量与下方区块首段保持同页。 */
  keepWithNext: boolean;
}

/** 主表字段网格中的单个键值项。 */
export interface FieldGridItem {
  itemId: string;
  label: string;
  fieldKey: string;
  required: boolean;
  format?: FieldFormatOptions;
}

/** 主表字段网格区块。 */
export interface FieldGridBlock extends ReportBlockBase {
  kind: 'fieldGrid';
  columns: number;
  fontSizePt?: number;
  items: FieldGridItem[];
}

/** 明细表列定义。 */
export interface TableColumn {
  columnId: string;
  headerText: string;
  /** 字段键或系统行号 `@rowNumber`。 */
  fieldKey: string;
  /** 相对列宽权重。 */
  widthWeight: number;
  align: TextAlign;
  required: boolean;
  format?: FieldFormatOptions;
  /** 超出单页剩余空间时是否允许跨页续排。 */
  allowRowSplit: boolean;
  /** 跨页续排时单元格顶部提示模板，支持 `{rowKey}` 与 `{rowNumber}`。 */
  continuationPrefixTemplate?: string;
}

/** 明细表表尾汇总单元格定义。 */
export interface TableSummaryCell {
  columnId: string;
  label?: string;
  fieldKey?: string;
  align?: TextAlign;
  format?: FieldFormatOptions;
}

/** 可跨页重复表头的明细表区块。 */
export interface TableBlock extends ReportBlockBase {
  kind: 'table';
  datasetKey: string;
  rowKeyField?: string;
  /** 兼容预留字段；当前引擎仅根据列中显式声明的 `@rowNumber` 输出行号。 */
  showRowNumber: boolean;
  repeatHeaderOnPages: boolean;
  keepHeaderWithFirstRow: boolean;
  fontSizePt?: number;
  headerFontSizePt?: number;
  emptyText: string;
  columns: TableColumn[];
  summaryCells: TableSummaryCell[];
}

/** 签字复核区单个签字格定义（单人字段与多人集合 `entriesFieldKey` 互斥）。 */
export interface SignatureSlot {
  slotId: string;
  roleTitle: string;
  nameFieldKey?: string;
  dateFieldKey?: string;
  minHeightMm: number;
  entriesFieldKey?: string;
  entryNameField?: string;
  entryDepartmentField?: string;
  entryDateField?: string;
  blankHint?: string;
  placement?: SignatureSlotPlacement;
}

/** 签字复核区区块，支持普通网格与分栏组合布局。 */
export interface SignatureGridBlock extends ReportBlockBase {
  kind: 'signatureGrid';
  columns: number;
  fontSizePt?: number;
  keepTogether: KeepTogetherMode;
  slots: SignatureSlot[];
  layoutMode?: SignatureLayoutMode;
  headerTextTemplate?: string;
  leftColumnWeight?: number;
  rightColumnWeight?: number;
  leftColumns?: number;
  rightColumns?: number;
}

/** 受控图片区块（静态 `resourceKey` 与动态 `resourceKeyField` 互斥）。 */
export interface ImageBlock extends ReportBlockBase {
  kind: 'image';
  resourceKey?: string;
  resourceKeyField?: string;
  /** 预留替代文本字段。 */
  altText?: string;
  widthMm: number;
  heightMm: number;
  align: TextAlign;
  required: boolean;
  captionTemplate?: string;
  captionFontSizePt?: number;
}

/** 勾选组候选项定义。 */
export interface CheckOption {
  optionKey: string;
  label: string;
}

/** 矢量勾选组区块。 */
export interface CheckGroupBlock extends ReportBlockBase {
  kind: 'checkGroup';
  fieldKey: string;
  columns: number;
  fontSizePt?: number;
  required: boolean;
  options: CheckOption[];
}

/** 嵌套分组区块。 */
export interface GroupBlock extends ReportBlockBase {
  kind: 'group';
  datasetKey: string;
  groupKeyField?: string;
  headerTemplate?: string;
  footerTemplate?: string;
  headerFontSizePt?: number;
  footerFontSizePt?: number;
  keepHeaderWithFirstChild: boolean;
  repeatHeaderOnPages: boolean;
  continuationSuffix?: string;
  emptyText: string;
  children: ReportBlock[];
}

/** 受控矢量条码/二维码区块（`fieldKey` 与 `valueTemplate` 互斥）。 */
export interface BarcodeBlock extends ReportBlockBase {
  kind: 'barcode';
  symbology: BarcodeSymbology;
  fieldKey?: string;
  valueTemplate?: string;
  widthMm: number;
  heightMm: number;
  align: TextAlign;
  required: boolean;
  showValueText: boolean;
  valueFontSizePt?: number;
  /** 静区模块数（未指定时 Code128 默认 10，QR 默认 4）。 */
  quietZoneModules?: number;
  qrEccLevel?: QrErrorCorrectionLevel;
  captionTemplate?: string;
  captionFontSizePt?: number;
}

/** 报表模板支持的全部区块联合类型。 */
export type ReportBlock =
  | TitleBlock
  | ParagraphBlock
  | FieldGridBlock
  | TableBlock
  | SignatureGridBlock
  | ImageBlock
  | CheckGroupBlock
  | GroupBlock
  | BarcodeBlock;

/** 通用报表模板根契约。 */
export interface ReportTemplate {
  schemaVersion: string;
  templateKey: string;
  name: string;
  page: PageSettings;
  header?: HeaderFooterBand;
  footer?: HeaderFooterBand;
  blocks: ReportBlock[];
}

/** 字段目录数据类型。 */
export type FieldDataType = 'string' | 'number' | 'date' | 'boolean' | 'collection';

/** 字段目录中的单个字段或集合定义。 */
export interface FieldDescriptor {
  fieldKey: string;
  label: string;
  dataType: FieldDataType;
  required: boolean;
  nullable?: boolean;
  unit?: string;
  decimals?: number;
  sampleValue?: string;
  children?: FieldDescriptor[];
}

/** 宿主提供的字段目录契约。 */
export interface DataCatalog {
  catalogKey: string;
  version: string;
  fields: FieldDescriptor[];
}

/** 结构化渲染诊断信息。 */
export interface RenderDiagnostic {
  severity: DiagnosticSeverity;
  code: DiagnosticCode;
  stage: RenderStage;
  blockId?: string;
  columnId?: string;
  fieldKey?: string;
  recordKey?: string;
  pageNumber?: number;
  expression?: string;
  suggestion?: string;
  message: string;
}

/** 渲染条件快照，用于判断当前预览结果是否已过期。 */
export interface ViewerCriteriaSnapshot {
  templateKey: string;
  templateRevision: string;
  criteriaHash: string;
}

/** `<TenonViewer />` 展示的已生成制品元数据。 */
export interface ViewerArtifactState {
  artifactId: string;
  purpose: 'previewSample' | 'formalCandidate' | 'formalArchive';
  pageCount: number;
  pdfSha256: string;
  generatedAt: string;
  fileName?: string;
  templateVersionLabel?: string;
  datasetLabel?: string;
  applied: ViewerCriteriaSnapshot;
}

/** 判断当前展示的 PDF 制品相对于待应用条件是否已过期。 */
export function isViewerStateStale(
  artifact: ViewerArtifactState | null,
  pending: ViewerCriteriaSnapshot | null,
): boolean {
  if (!artifact || !pending) {
    return false;
  }

  return (
    artifact.applied.templateKey !== pending.templateKey ||
    artifact.applied.templateRevision !== pending.templateRevision ||
    artifact.applied.criteriaHash !== pending.criteriaHash
  );
}

/** 运行时类型守卫：检查未知值是否具备 `ReportTemplate` 的基本结构。 */
export function isReportTemplate(value: unknown): value is ReportTemplate {
  if (!value || typeof value !== 'object') {
    return false;
  }

  const candidate = value as Partial<ReportTemplate>;
  return (
    typeof candidate.schemaVersion === 'string' &&
    typeof candidate.templateKey === 'string' &&
    typeof candidate.name === 'string' &&
    Array.isArray(candidate.blocks) &&
    typeof candidate.page === 'object' &&
    candidate.page !== null
  );
}

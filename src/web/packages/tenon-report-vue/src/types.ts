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

export interface BindingOptions {
  mode?: BindingMode;
}

export interface PageWatermarkOptions {
  text: string;
  fontSizePt?: number;
  angleDegrees?: number;
  opacity?: number;
  colorHex?: string;
  repeatTile?: boolean;
}

export type DiagnosticCode =
  | 'INVALID_SCHEMA'
  | 'MISSING_REQUIRED_FIELD'
  | 'FIELD_TYPE_MISMATCH'
  | 'MISSING_FONT_GLYPH'
  | 'BLOCK_OVERFLOW_PAGE'
  | 'RESOURCE_NOT_AUTHORIZED'
  | 'FONT_NOT_REGISTERED'
  | 'UNDEFINED_FIELD';

export interface FieldFormatOptions {
  decimals?: number;
  useGrouping?: boolean;
  prefix?: string;
  unit?: string;
}

export interface PageSettings {
  widthMm: number;
  heightMm: number;
  orientation: PageOrientation;
  marginTopMm: number;
  marginRightMm: number;
  marginBottomMm: number;
  marginLeftMm: number;
  fontKey: string;
}

export interface HeaderFooterBand {
  leftText?: string;
  centerText?: string;
  rightText?: string;
  fontSizePt?: number;
  heightMm?: number;
}

export interface ReportBlockBase {
  blockId: string;
  label: string;
}

export interface TitleBlock extends ReportBlockBase {
  kind: 'title';
  textTemplate: string;
  fontSizePt: number;
  bold: boolean;
  align: TextAlign;
  keepWithNext: boolean;
}

export interface ParagraphBlock extends ReportBlockBase {
  kind: 'paragraph';
  textTemplate: string;
  fontSizePt: number;
  lineHeightMultiplier: number;
  keepWithNext: boolean;
}

export interface FieldGridItem {
  itemId: string;
  label: string;
  fieldKey: string;
  required: boolean;
  format?: FieldFormatOptions;
}

export interface FieldGridBlock extends ReportBlockBase {
  kind: 'fieldGrid';
  columns: number;
  items: FieldGridItem[];
}

export interface TableColumn {
  columnId: string;
  headerText: string;
  fieldKey: string;
  widthWeight: number;
  align: TextAlign;
  required: boolean;
  format?: FieldFormatOptions;
  allowRowSplit: boolean;
  continuationPrefixTemplate?: string;
}

export interface TableSummaryCell {
  columnId: string;
  label?: string;
  fieldKey?: string;
  align?: TextAlign;
  format?: FieldFormatOptions;
}

export interface TableBlock extends ReportBlockBase {
  kind: 'table';
  datasetKey: string;
  rowKeyField?: string;
  showRowNumber: boolean;
  repeatHeaderOnPages: boolean;
  keepHeaderWithFirstRow: boolean;
  emptyText: string;
  columns: TableColumn[];
  summaryCells: TableSummaryCell[];
}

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

export interface ImageBlock extends ReportBlockBase {
  kind: 'image';
  resourceKey?: string;
  resourceKeyField?: string;
  altText?: string;
  widthMm: number;
  heightMm: number;
  align: TextAlign;
  required: boolean;
  captionTemplate?: string;
  captionFontSizePt?: number;
}

export interface CheckOption {
  optionKey: string;
  label: string;
}

export interface CheckGroupBlock extends ReportBlockBase {
  kind: 'checkGroup';
  fieldKey: string;
  columns: number;
  fontSizePt?: number;
  required: boolean;
  options: CheckOption[];
}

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
  quietZoneModules?: number;
  qrEccLevel?: QrErrorCorrectionLevel;
  captionTemplate?: string;
  captionFontSizePt?: number;
}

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

export interface ReportTemplate {
  schemaVersion: string;
  templateKey: string;
  name: string;
  page: PageSettings;
  header?: HeaderFooterBand;
  footer?: HeaderFooterBand;
  blocks: ReportBlock[];
}

export type FieldDataType = 'string' | 'number' | 'date' | 'boolean' | 'collection';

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

export interface DataCatalog {
  catalogKey: string;
  version: string;
  fields: FieldDescriptor[];
}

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

export interface ViewerCriteriaSnapshot {
  templateKey: string;
  templateRevision: string;
  criteriaHash: string;
}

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

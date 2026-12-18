<script setup lang="ts">
import { computed, nextTick, ref, toRaw, watch } from 'vue';
import {
  NButton,
  NButtonGroup,
  NDivider,
  NEmpty,
  NIcon,
  NInput,
  NInputNumber,
  NSelect,
  NSwitch,
  NTag,
  NTooltip,
} from 'naive-ui';
import {
  AddOutline,
  ArrowDownOutline,
  ArrowRedoOutline,
  ArrowUndoOutline,
  ArrowUpOutline,
  BarcodeOutline,
  CheckboxOutline,
  CloudUploadOutline,
  CopyOutline,
  CreateOutline,
  DocumentOutline,
  DocumentTextOutline,
  GridOutline,
  ImageOutline,
  LayersOutline,
  ListOutline,
  PlayOutline,
  QrCodeOutline,
  ReaderOutline,
  SaveOutline,
  SearchOutline,
  TrashOutline,
} from '@vicons/ionicons5';
import { HistoryManager } from '../history';
import {
  PAGE_SIZE_PRESETS,
  addScalarFieldToTemplate,
  applyPageSizePreset,
  createBarcodeBlock,
  createCheckGroupBlock,
  createColumnFromField,
  createFieldGridBlock,
  createGroupFromCollection,
  createImageBlock,
  createParagraphBlock,
  createQrCodeBlock,
  createSignatureGridBlock,
  createTableFromCollection,
  createTitleBlock,
  detectPageSizePresetKey,
  findBlockLocation,
  moveItem,
  newId,
  resolveScopedCatalogFields,
} from '../templateOps';
import type {
  BarcodeBlock,
  BarcodeSymbology,
  BindingMode,
  CheckGroupBlock,
  DataCatalog,
  FieldDescriptor,
  FieldFormatOptions,
  FieldGridBlock,
  GroupBlock,
  ImageBlock,
  ParagraphBlock,
  QrErrorCorrectionLevel,
  RenderDiagnostic,
  ReportBlock,
  ReportTemplate,
  SignatureGridBlock,
  SignatureLayoutMode,
  SignatureSlot,
  SignatureSlotPlacement,
  TableBlock,
  TableColumn,
  TextAlign,
  TitleBlock,
} from '../types';

const props = withDefaults(
  defineProps<{
    template: ReportTemplate;
    catalog: DataCatalog;
    diagnostics?: RenderDiagnostic[];
    samples?: Array<{ key: string; label: string }>;
    selectedSampleKey?: string;
    revision?: number;
    saving?: boolean;
    previewing?: boolean;
    readonly?: boolean;
    viewMode?: 'design' | 'split' | 'preview';
    hideCreateActions?: boolean;
    bindingMode?: BindingMode;
  }>(),
  {
    diagnostics: () => [],
    samples: () => [],
    selectedSampleKey: undefined,
    revision: undefined,
    saving: false,
    previewing: false,
    readonly: false,
    viewMode: 'design',
    hideCreateActions: false,
    bindingMode: undefined,
  },
);

const emit = defineEmits<{
  (e: 'update:template', value: ReportTemplate): void;
  (e: 'update:selectedSampleKey', value: string): void;
  (e: 'save'): void;
  (e: 'publish'): void;
  (e: 'preview'): void;
  (e: 'create-blank'): void;
  (e: 'duplicate'): void;
}>();

const FIELD_DRAG_TYPE = 'application/x-tenon-field';
const BLOCK_KIND_LABEL: Record<ReportBlock['kind'], string> = {
  title: '标题',
  paragraph: '段落',
  fieldGrid: '主表字段',
  table: '明细表',
  signatureGrid: '签字区',
  image: '图片',
  checkGroup: '勾选组',
  group: '分组',
  barcode: '条码',
};

const history = new HistoryManager<ReportTemplate>(props.template);
const canUndo = ref(false);
const canRedo = ref(false);
let lastEmitted: ReportTemplate | null = null;

const leftTab = ref<'fields' | 'structure'>('fields');
const fieldSearch = ref('');
const selectedBlockId = ref<string | null>(null);
const selectedColumnId = ref<string | null>(null);
const rootEl = ref<HTMLElement | null>(null);

function syncFlags(): void {
  canUndo.value = history.canUndo;
  canRedo.value = history.canRedo;
}

function ensureSelectionValid(): void {
  const loc = findBlockLocation(props.template.blocks, selectedBlockId.value);
  if (selectedBlockId.value && !loc) {
    selectedBlockId.value = null;
    selectedColumnId.value = null;
    return;
  }

  const block = loc?.block;
  if (selectedColumnId.value && !(block?.kind === 'table' && block.columns.some((c) => c.columnId === selectedColumnId.value))) {
    selectedColumnId.value = null;
  }
}

watch(
  () => props.template,
  (next) => {
    if (toRaw(next) === lastEmitted) {
      ensureSelectionValid();
      return;
    }

    history.reset(next);
    syncFlags();
    ensureSelectionValid();
  },
);

function apply(next: ReportTemplate, coalesceKey?: string): void {
  if (props.readonly) {
    return;
  }

  history.push(next, coalesceKey);
  lastEmitted = next;
  emit('update:template', next);
  syncFlags();
}

function commit(mutator: (draft: ReportTemplate) => void, coalesceKey?: string): void {
  const draft = history.current;
  mutator(draft);
  apply(draft, coalesceKey);
}

function undo(): void {
  const previous = history.undo();
  if (previous) {
    lastEmitted = previous;
    emit('update:template', previous);
    syncFlags();
    ensureSelectionValid();
  }
}

function redo(): void {
  const next = history.redo();
  if (next) {
    lastEmitted = next;
    emit('update:template', next);
    syncFlags();
    ensureSelectionValid();
  }
}

// ───────────── 选择与派生数据 ─────────────

const selectedLocation = computed(() => findBlockLocation(props.template.blocks, selectedBlockId.value) ?? null);
const selectedBlock = computed(() => selectedLocation.value?.block ?? null);
const selText = computed<TitleBlock | ParagraphBlock | null>(() => {
  const b = selectedBlock.value;
  return b && (b.kind === 'title' || b.kind === 'paragraph') ? b : null;
});
const selGrid = computed<FieldGridBlock | null>(() => (selectedBlock.value?.kind === 'fieldGrid' ? selectedBlock.value : null));
const selTable = computed<TableBlock | null>(() => (selectedBlock.value?.kind === 'table' ? selectedBlock.value : null));
const selSignature = computed<SignatureGridBlock | null>(() =>
  selectedBlock.value?.kind === 'signatureGrid' ? selectedBlock.value : null,
);
const selImage = computed<ImageBlock | null>(() => (selectedBlock.value?.kind === 'image' ? selectedBlock.value : null));
const selCheck = computed<CheckGroupBlock | null>(() => (selectedBlock.value?.kind === 'checkGroup' ? selectedBlock.value : null));
const selGroup = computed<GroupBlock | null>(() => (selectedBlock.value?.kind === 'group' ? selectedBlock.value : null));
const selBarcode = computed<BarcodeBlock | null>(() => (selectedBlock.value?.kind === 'barcode' ? selectedBlock.value : null));
const selColumn = computed<TableColumn | null>(
  () => selTable.value?.columns.find((c) => c.columnId === selectedColumnId.value) ?? null,
);

const scalarFields = computed(() => props.catalog.fields.filter((f) => f.dataType !== 'collection'));
const collectionFields = computed(() => props.catalog.fields.filter((f) => f.dataType === 'collection'));

const filteredScalarFields = computed(() => {
  const q = fieldSearch.value.trim().toLowerCase();
  if (!q) {
    return scalarFields.value;
  }
  return scalarFields.value.filter(
    (f) => f.label.toLowerCase().includes(q) || f.fieldKey.toLowerCase().includes(q),
  );
});

const filteredCollectionFields = computed(() => {
  const q = fieldSearch.value.trim().toLowerCase();
  if (!q) {
    return collectionFields.value;
  }
  return collectionFields.value.filter(
    (f) =>
      f.label.toLowerCase().includes(q) ||
      f.fieldKey.toLowerCase().includes(q) ||
      (f.children ?? []).some((c) => c.label.toLowerCase().includes(q) || c.fieldKey.toLowerCase().includes(q)),
  );
});

const sampleOptions = computed(() => props.samples.map((s) => ({ label: s.label, value: s.key })));
const orientationOptions = [
  { label: '纵向', value: 'portrait' },
  { label: '横向', value: 'landscape' },
];
const pageSizePresetOptions = [
  ...PAGE_SIZE_PRESETS.map((p) => ({ label: p.label, value: p.key })),
  { label: '自定义尺寸', value: 'custom' },
];
const currentPagePresetKey = computed(() => detectPageSizePresetKey(props.template.page));
const effectivePageWidthMm = computed(() =>
  props.template.page.orientation === 'landscape' ? props.template.page.heightMm : props.template.page.widthMm,
);
const effectivePageHeightMm = computed(() =>
  props.template.page.orientation === 'landscape' ? props.template.page.widthMm : props.template.page.heightMm,
);
const pageSizeBadgeLabel = computed(() => {
  const preset = PAGE_SIZE_PRESETS.find((p) => p.key === currentPagePresetKey.value);
  return preset ? preset.shortLabel : '自定义';
});
const paperCustomStyle = computed(() => {
  if (currentPagePresetKey.value === 'a4') {
    return undefined;
  }
  const pxPerMm = 2.95;
  const maxW = Math.round(Math.max(240, Math.min(860, effectivePageWidthMm.value * pxPerMm)));
  const minH = Math.round(Math.max(180, Math.min(1100, effectivePageHeightMm.value * pxPerMm)));
  return { maxWidth: `${maxW}px`, minHeight: `${minH}px` };
});
const barcodeSymbologyOptions: Array<{ label: string; value: BarcodeSymbology }> = [
  { label: 'Code 128 一维码', value: 'code128' },
  { label: 'QR 二维码', value: 'qrCode' },
];
const qrEccOptions: Array<{ label: string; value: QrErrorCorrectionLevel }> = [
  { label: 'L（7% 低容错）', value: 'l' },
  { label: 'M（15% 标准）', value: 'm' },
  { label: 'Q（25% 较高）', value: 'q' },
  { label: 'H（30% 最高）', value: 'h' },
];
const firstStringFieldKey = computed(() => scalarFields.value.find((f) => f.dataType === 'string')?.fieldKey ?? '');
const keepTogetherOptions = [
  { label: '整体保持同页', value: 'required' },
  { label: '允许分页', value: 'auto' },
];
const signatureLayoutModeOptions = [
  { label: '等宽网格', value: 'grid' },
  { label: '左右组合栏', value: 'splitColumns' },
];
const signaturePlacementOptions = [
  { label: '默认位置', value: 'auto' },
  { label: '顶部通栏', value: 'top' },
  { label: '左栏', value: 'left' },
  { label: '右栏', value: 'right' },
];
const signatureBindingModeOptions = [
  { label: '单人字段 / 留白', value: 'single' },
  { label: '多人记录集合', value: 'collection' },
];
const slotBindingModeDraft = ref<Record<string, 'single' | 'collection'>>({});
const scopedScalarOptions = computed(() =>
  scopedScalarFields.value.map((f) => ({ label: `${f.label}（${f.fieldKey}）`, value: f.fieldKey })),
);
const scopedScalarOptionalOptions = computed(() => [
  { label: '（使用图片编码）', value: '' },
  ...scopedScalarOptions.value,
]);
const scopedBarcodeFieldOptionalOptions = computed(() => [
  { label: '（使用内容模板）', value: '' },
  ...scopedScalarFields.value
    .filter((f) => f.dataType === 'string' || f.fieldKey === selBarcode.value?.fieldKey)
    .map((f) => ({ label: `${f.label}（${f.fieldKey}）`, value: f.fieldKey })),
]);
const scalarFieldOptionalOptions = computed(() => [
  { label: '（留空 / 仅文字）', value: '' },
  ...scalarFields.value.map((f) => ({ label: `${f.label}（${f.fieldKey}）`, value: f.fieldKey })),
]);
const rootScalarFieldOptions = computed(() =>
  scalarFields.value.map((f) => ({ label: `${f.label}（${f.fieldKey}）`, value: f.fieldKey })),
);
const scopedCollectionOptions = computed(() =>
  scopedCollectionFields.value.map((f) => ({ label: `${f.label}（${f.fieldKey}）`, value: f.fieldKey })),
);

function tableRowKeyOptions(table: TableBlock) {
  return [
    { label: '（使用行号）', value: '' },
    ...datasetChildren(table).map((f) => ({ label: `${f.label}（${f.fieldKey}）`, value: f.fieldKey })),
  ];
}

function tableColumnFieldOptions(table: TableBlock) {
  return [
    { label: '序号（@rowNumber）', value: '@rowNumber' },
    ...datasetChildren(table).map((f) => ({ label: `${f.label}（${f.fieldKey}）`, value: f.fieldKey })),
  ];
}

function tableColumnOptions(table: TableBlock) {
  return table.columns.map((c) => ({ label: c.headerText, value: c.columnId }));
}

function groupKeyFieldOptions(group: GroupBlock) {
  return [
    { label: '（使用组号）', value: '' },
    ...groupChildrenFields(group)
      .filter((x) => x.dataType !== 'collection')
      .map((f) => ({ label: `${f.label}（${f.fieldKey}）`, value: f.fieldKey })),
  ];
}

function optNum(value: number | null): number | undefined {
  return value === null || !Number.isFinite(value) ? undefined : Math.max(0, Math.min(10, Math.trunc(value)));
}

/** 当前选中区块所在词法作用域对应的候选字段（分组内优先展示本分组字段 + 外层标量）。 */
const scopedCatalogFields = computed<FieldDescriptor[]>(() => {
  const ancestors = selectedLocation.value?.ancestorGroups ?? [];
  return resolveScopedCatalogFields(props.catalog, ancestors);
});
const scopedScalarFields = computed<FieldDescriptor[]>(() => {
  const local = scopedCatalogFields.value.filter((f) => f.dataType !== 'collection');
  const seen = new Set(local.map((f) => f.fieldKey));
  return [...local, ...scalarFields.value.filter((f) => !seen.has(f.fieldKey))];
});
const scopedCollectionFields = computed<FieldDescriptor[]>(() =>
  scopedCatalogFields.value.filter((f) => f.dataType === 'collection'),
);

function datasetChildren(table: TableBlock): FieldDescriptor[] {
  const loc = findBlockLocation(props.template.blocks, table.blockId);
  const scopeFields = resolveScopedCatalogFields(props.catalog, loc?.ancestorGroups ?? []);
  return scopeFields.find((f) => f.fieldKey === table.datasetKey)?.children ?? [];
}

function groupChildrenFields(group: GroupBlock): FieldDescriptor[] {
  const loc = findBlockLocation(props.template.blocks, group.blockId);
  const scopeFields = resolveScopedCatalogFields(props.catalog, loc?.ancestorGroups ?? []);
  return scopeFields.find((f) => f.fieldKey === group.datasetKey)?.children ?? [];
}

/** 文档结构树的扁平展示项（含分组内嵌套子区块，按缩进层级展示）。 */
interface FlatTreeBlock {
  block: ReportBlock;
  depth: number;
  index: number;
  siblingCount: number;
}

function flattenBlocks(blocks: ReportBlock[], depth = 0): FlatTreeBlock[] {
  const result: FlatTreeBlock[] = [];
  blocks.forEach((block, index) => {
    result.push({ block, depth, index, siblingCount: blocks.length });
    if (block.kind === 'group') {
      result.push(...flattenBlocks(block.children, depth + 1));
    }
  });
  return result;
}

const flatTreeBlocks = computed(() => flattenBlocks(props.template.blocks));

const errorBlockIds = computed(
  () => new Set(props.diagnostics.filter((d) => d.severity === 'error' && d.blockId).map((d) => d.blockId as string)),
);
const errorColumnKeys = computed(
  () =>
    new Set(
      props.diagnostics
        .filter((d) => d.severity === 'error' && d.blockId && d.columnId)
        .map((d) => `${d.blockId}:${d.columnId}`),
    ),
);
const errorCount = computed(() => props.diagnostics.filter((d) => d.severity === 'error').length);
const warningBlockIds = computed(
  () => new Set(props.diagnostics.filter((d) => d.severity === 'warning' && d.blockId).map((d) => d.blockId as string)),
);
const warningColumnKeys = computed(
  () =>
    new Set(
      props.diagnostics
        .filter((d) => d.severity === 'warning' && d.blockId && d.columnId)
        .map((d) => `${d.blockId}:${d.columnId}`),
    ),
);
const warningCount = computed(() => props.diagnostics.filter((d) => d.severity === 'warning').length);

function selectExpressionInInput(el: HTMLElement | null | undefined, expression?: string): void {
  if (!el) {
    return;
  }
  el.scrollIntoView({ block: 'center' });
  el.focus();
  if (expression && (el instanceof HTMLInputElement || el instanceof HTMLTextAreaElement)) {
    const idx = el.value.indexOf(expression);
    if (idx >= 0) {
      el.setSelectionRange(idx, idx + expression.length);
    }
  }
}

function selectPage(): void {
  selectedBlockId.value = null;
  selectedColumnId.value = null;
  focusedBandTarget.value = null;
}

function selectBlock(blockId: string, columnId: string | null = null): void {
  selectedBlockId.value = blockId;
  selectedColumnId.value = columnId;
  focusedBandTarget.value = null;
}

/** 供宿主在用户点击查看器诊断时调用：按稳定的 blockId / columnId 递归聚焦到对应控件（支持页眉页脚区域与分组内嵌套区块）。 */
function focusDiagnostic(diagnostic: RenderDiagnostic): void {
  if (diagnostic.blockId === 'page-settings') {
    selectPage();
    void nextTick(() => {
      const col = diagnostic.columnId;
      const testId =
        col === 'widthMm'
          ? 'prop-page-width'
          : col === 'heightMm'
            ? 'prop-page-height'
            : col
              ? `prop-${col}`
              : 'prop-page-width';
      const input = rootEl.value?.querySelector<HTMLElement>(`[data-testid="${testId}"]`);
      selectExpressionInInput(input, diagnostic.expression);
    });
    return;
  }

  if (diagnostic.blockId === 'page-header' || diagnostic.blockId === 'page-footer') {
    const band: BandName = diagnostic.blockId === 'page-header' ? 'header' : 'footer';
    const col = diagnostic.columnId;
    const side: BandSideKey =
      col === 'center' ? 'centerText' : col === 'right' ? 'rightText' : 'leftText';
    selectedBlockId.value = null;
    selectedColumnId.value = null;
    if (band === 'header') {
      activeHeaderSide.value = side;
    } else {
      activeFooterSide.value = side;
    }
    focusedBandTarget.value =
      col === 'left' || col === 'center' || col === 'right'
        ? `${diagnostic.blockId}:${col}`
        : diagnostic.blockId;
    const targetShort = col === 'center' || col === 'right' ? col : 'left';
    void nextTick(() => {
      const input = rootEl.value?.querySelector<HTMLElement>(`[data-testid="prop-${band}-${targetShort}"]`);
      selectExpressionInInput(input, diagnostic.expression);
    });
    return;
  }

  const block = findBlockLocation(props.template.blocks, diagnostic.blockId ?? null)?.block;
  if (!block) {
    selectPage();
    return;
  }

  const hasColumn = block.kind === 'table' && block.columns.some((c) => c.columnId === diagnostic.columnId);
  selectBlock(block.blockId, hasColumn ? (diagnostic.columnId ?? null) : null);

  void nextTick(() => {
    const root = rootEl.value;
    if (!root) {
      return;
    }

    if (block.kind === 'title' || block.kind === 'paragraph') {
      selectExpressionInInput(root.querySelector<HTMLElement>('[data-testid="prop-text"]'), diagnostic.expression);
      return;
    }

    if (block.kind === 'fieldGrid' && diagnostic.columnId) {
      const card = root.querySelector<HTMLElement>(`[data-testid="grid-item-${diagnostic.columnId}"]`);
      card?.scrollIntoView({ block: 'center' });
      card?.querySelector<HTMLElement>('input, textarea')?.focus();
      return;
    }

    if (block.kind === 'table') {
      if (hasColumn) {
        root.querySelector<HTMLElement>('[data-testid="column-properties"]')?.scrollIntoView({ block: 'center' });
      } else if (diagnostic.fieldKey) {
        root.querySelector<HTMLElement>('[data-testid="prop-summary-field"]')?.scrollIntoView({ block: 'center' });
      }
      return;
    }

    if (block.kind === 'signatureGrid') {
      if (diagnostic.columnId === 'header') {
        selectExpressionInInput(root.querySelector<HTMLElement>('[data-testid="prop-sig-header-text"]'), diagnostic.expression);
      } else if (diagnostic.columnId) {
        const slotCard = root.querySelector<HTMLElement>(`[data-testid="slot-${diagnostic.columnId}"]`);
        slotCard?.scrollIntoView({ block: 'center' });
      }
      return;
    }

    if (block.kind === 'group') {
      if (diagnostic.columnId === 'header') {
        selectExpressionInInput(root.querySelector<HTMLElement>('[data-testid="prop-group-header"]'), diagnostic.expression);
      } else if (diagnostic.columnId === 'footer') {
        selectExpressionInInput(root.querySelector<HTMLElement>('[data-testid="prop-group-footer"]'), diagnostic.expression);
      } else {
        root.querySelector<HTMLElement>('[data-testid="prop-group-dataset"]')?.scrollIntoView({ block: 'center' });
      }
      return;
    }

    if (block.kind === 'image') {
      if (diagnostic.columnId === 'caption') {
        selectExpressionInInput(root.querySelector<HTMLElement>('[data-testid="prop-image-caption"]'), diagnostic.expression);
      } else {
        root.querySelector<HTMLElement>('[data-testid="prop-image-resource-field"]')?.scrollIntoView({ block: 'center' });
      }
      return;
    }

    if (block.kind === 'checkGroup') {
      root.querySelector<HTMLElement>('[data-testid="prop-check-field"]')?.scrollIntoView({ block: 'center' });
      return;
    }

    if (block.kind === 'barcode') {
      if (diagnostic.columnId === 'caption') {
        selectExpressionInInput(root.querySelector<HTMLElement>('[data-testid="prop-barcode-caption"]'), diagnostic.expression);
      } else if (diagnostic.columnId === 'value' || block.valueTemplate) {
        selectExpressionInInput(root.querySelector<HTMLElement>('[data-testid="prop-barcode-template"]'), diagnostic.expression);
      } else {
        root.querySelector<HTMLElement>('[data-testid="prop-barcode-field"]')?.scrollIntoView({ block: 'center' });
      }
    }
  });
}

defineExpose({ focusDiagnostic });

// ───────────── 输入辅助 ─────────────

function testIdProps(id: string): Record<string, string> {
  return { 'data-testid': id };
}

function editBlock<K extends ReportBlock['kind']>(
  blockId: string | undefined,
  kind: K,
  fn: (block: Extract<ReportBlock, { kind: K }>) => void,
  coalesceKey?: string,
): void {
  if (!blockId) {
    return;
  }

  commit(
    (draft) => {
      const block = findBlockLocation(draft.blocks, blockId)?.block;
      if (block && block.kind === kind) {
        fn(block as Extract<ReportBlock, { kind: K }>);
      }
    },
    coalesceKey ? `${blockId}:${coalesceKey}` : undefined,
  );
}

function editSelectedColumn(fn: (column: TableColumn) => void, coalesceKey?: string): void {
  const blockId = selectedBlockId.value;
  const columnId = selectedColumnId.value;
  if (!blockId || !columnId) {
    return;
  }

  editBlock(
    blockId,
    'table',
    (table) => {
      const column = table.columns.find((c) => c.columnId === columnId);
      if (column) {
        fn(column);
      }
    },
    coalesceKey ? `${columnId}:${coalesceKey}` : undefined,
  );
}

function patchFormat(format: FieldFormatOptions | undefined, patch: Partial<FieldFormatOptions>): FieldFormatOptions | undefined {
  const merged: FieldFormatOptions = { ...(format ?? {}), ...patch };
  for (const key of Object.keys(merged) as Array<keyof FieldFormatOptions>) {
    const value = merged[key];
    if (value === undefined || value === '' || value === false) {
      delete merged[key];
    }
  }

  return Object.keys(merged).length > 0 ? merged : undefined;
}

function setOptionalFormat(target: { format?: FieldFormatOptions }, patch: Partial<FieldFormatOptions>): void {
  const next = patchFormat(target.format, patch);
  if (next) {
    target.format = next;
  } else {
    delete target.format;
  }
}

// ───────────── 页面 / 页眉页脚 ─────────────

type BandName = 'header' | 'footer';
type BandSideKey = 'leftText' | 'centerText' | 'rightText';

const BAND_SIDES: Array<{ key: BandSideKey; short: 'left' | 'center' | 'right'; label: string }> = [
  { key: 'leftText', short: 'left', label: '左侧' },
  { key: 'centerText', short: 'center', label: '中间' },
  { key: 'rightText', short: 'right', label: '右侧' },
];
const BAND_SIDE_SHORT: Record<BandSideKey, 'left' | 'center' | 'right'> = {
  leftText: 'left',
  centerText: 'center',
  rightText: 'right',
};
const BAND_SIDE_LABEL: Record<BandSideKey, string> = {
  leftText: '左侧',
  centerText: '中间',
  rightText: '右侧',
};

const activeHeaderSide = ref<BandSideKey>('leftText');
const activeFooterSide = ref<BandSideKey>('leftText');
const focusedBandTarget = ref<string | null>(null);
const bandSelectionMap = ref<Record<string, { start: number; end: number }>>({});
const headerInsertField = ref<string | null>(null);
const footerInsertField = ref<string | null>(null);

function applyBandTextToDraft(draft: ReportTemplate, band: BandName, side: BandSideKey, value: string): void {
  const current = draft[band] ?? {};
  const next = { ...current, [side]: value || undefined };
  if (
    !next.leftText &&
    !next.centerText &&
    !next.rightText &&
    next.fontSizePt === undefined &&
    next.heightMm === undefined
  ) {
    delete draft[band];
  } else {
    draft[band] = next;
  }
}

function editBand(band: BandName, side: BandSideKey, value: string): void {
  if (band === 'header') {
    activeHeaderSide.value = side;
  } else {
    activeFooterSide.value = side;
  }
  commit((draft) => {
    applyBandTextToDraft(draft, band, side, value);
  }, `band:${band}:${side}`);
  bandSelectionMap.value = {
    ...bandSelectionMap.value,
    [`${band}:${side}`]: { start: value.length, end: value.length },
  };
}

function editBandNumber(band: BandName, prop: 'fontSizePt' | 'heightMm', value: number | null): void {
  if (value === null || !Number.isFinite(value)) {
    return;
  }
  const clamped = prop === 'fontSizePt'
    ? Math.max(5, Math.min(36, Number(value.toFixed(1))))
    : Math.max(4, Math.min(80, Number(value.toFixed(1))));
  commit((draft) => {
    draft[band] = { ...(draft[band] ?? {}), [prop]: clamped };
  }, `band:${band}:${prop}`);
}

function captureBandCursor(band: BandName, side: BandSideKey, event: Event): void {
  if (band === 'header') {
    activeHeaderSide.value = side;
  } else {
    activeFooterSide.value = side;
  }
  focusedBandTarget.value = `page-${band}:${BAND_SIDE_SHORT[side]}`;
  const target = event.target;
  if (target instanceof HTMLTextAreaElement || target instanceof HTMLInputElement) {
    const start = target.selectionStart ?? target.value.length;
    const end = target.selectionEnd ?? start;
    bandSelectionMap.value = {
      ...bandSelectionMap.value,
      [`${band}:${side}`]: { start, end },
    };
  }
}

function focusBandEditor(band: BandName, side: BandSideKey): void {
  selectedBlockId.value = null;
  selectedColumnId.value = null;
  if (band === 'header') {
    activeHeaderSide.value = side;
  } else {
    activeFooterSide.value = side;
  }
  const short = BAND_SIDE_SHORT[side];
  focusedBandTarget.value = `page-${band}:${short}`;
  void nextTick(() => {
    const el = rootEl.value?.querySelector<HTMLElement>(`[data-testid="prop-${band}-${short}"]`);
    el?.scrollIntoView({ block: 'nearest' });
    el?.focus();
  });
}

function insertIntoBand(band: BandName, snippet: string): void {
  if (props.readonly || !snippet) {
    return;
  }

  const side = band === 'header' ? activeHeaderSide.value : activeFooterSide.value;
  const short = BAND_SIDE_SHORT[side];
  const current = props.template[band]?.[side] ?? '';
  const liveInput = rootEl.value?.querySelector<HTMLTextAreaElement | HTMLInputElement>(
    `[data-testid="prop-${band}-${short}"]`,
  );

  let range = bandSelectionMap.value[`${band}:${side}`];
  if (
    liveInput &&
    document.activeElement === liveInput &&
    liveInput.selectionStart !== null &&
    liveInput.selectionStart !== undefined
  ) {
    range = {
      start: liveInput.selectionStart,
      end: liveInput.selectionEnd ?? liveInput.selectionStart,
    };
  }

  const start = range ? Math.max(0, Math.min(current.length, range.start)) : current.length;
  const end = range ? Math.max(start, Math.min(current.length, range.end)) : current.length;
  const nextValue = `${current.slice(0, start)}${snippet}${current.slice(end)}`;

  commit((draft) => {
    applyBandTextToDraft(draft, band, side, nextValue);
  });

  const nextPos = start + snippet.length;
  bandSelectionMap.value = {
    ...bandSelectionMap.value,
    [`${band}:${side}`]: { start: nextPos, end: nextPos },
  };

  void nextTick(() => {
    const input = rootEl.value?.querySelector<HTMLTextAreaElement | HTMLInputElement>(
      `[data-testid="prop-${band}-${short}"]`,
    );
    if (input) {
      input.focus();
      input.setSelectionRange(nextPos, nextPos);
    }
  });
}

function onInsertBandField(band: BandName, fieldKey: string | null): void {
  if (!fieldKey) {
    return;
  }
  if (band === 'header') {
    headerInsertField.value = null;
  } else {
    footerInsertField.value = null;
  }
  insertIntoBand(band, `{{${fieldKey}}}`);
}

function fillPageNumber(band: BandName): void {
  commit((draft) => {
    draft[band] = { ...(draft[band] ?? {}), rightText: '第 {page} / {totalPages} 页' };
  });
}

type MarginKey = 'marginTopMm' | 'marginRightMm' | 'marginBottomMm' | 'marginLeftMm';
const MARGIN_FIELDS: Array<{ key: MarginKey; label: string }> = [
  { key: 'marginTopMm', label: '上边距 (mm)' },
  { key: 'marginRightMm', label: '右边距 (mm)' },
  { key: 'marginBottomMm', label: '下边距 (mm)' },
  { key: 'marginLeftMm', label: '左边距 (mm)' },
];

// ───────────── 区块增删排 ─────────────

function addBlock(block: ReportBlock): void {
  commit((draft) => {
    draft.blocks.push(block);
  });
  selectBlock(block.blockId);
}

function addChildToSelectedGroup(child: ReportBlock): void {
  const group = selGroup.value;
  if (!group) {
    return;
  }

  editBlock(group.blockId, 'group', (g) => {
    g.children.push(child);
  });
  selectBlock(child.blockId);
}

function addFieldToDocument(field: FieldDescriptor): void {
  if (props.readonly) {
    return;
  }

  if (field.dataType === 'collection') {
    addBlock(createTableFromCollection(field));
    return;
  }

  const gridId = selectedBlock.value?.kind === 'fieldGrid' ? selectedBlock.value.blockId : null;
  const result = addScalarFieldToTemplate(history.current, field, gridId);
  apply(result.template);
  selectBlock(result.blockId);
}

function removeBlock(blockId: string): void {
  commit((draft) => {
    const loc = findBlockLocation(draft.blocks, blockId);
    if (loc) {
      loc.siblings.splice(loc.index, 1);
    }
  });
  ensureSelectionValid();
  if (selectedBlockId.value === blockId) {
    selectPage();
  }
}

function moveBlock(blockId: string, delta: -1 | 1): void {
  commit((draft) => {
    const loc = findBlockLocation(draft.blocks, blockId);
    if (loc) {
      moveItem(loc.siblings, loc.index, delta);
    }
  });
}

// ───────────── 拖放 ─────────────

function onFieldDragStart(event: DragEvent, field: FieldDescriptor): void {
  event.dataTransfer?.setData(FIELD_DRAG_TYPE, field.fieldKey);
  event.dataTransfer?.setData('text/plain', field.fieldKey);
}

function onCanvasDrop(event: DragEvent): void {
  event.preventDefault();
  const key = event.dataTransfer?.getData(FIELD_DRAG_TYPE);
  const field = props.catalog.fields.find((f) => f.fieldKey === key);
  if (field) {
    addFieldToDocument(field);
  }
}

// ───────────── 明细表 ─────────────

function addColumn(): void {
  const table = selTable.value;
  if (!table) {
    return;
  }

  const children = datasetChildren(table);
  const used = new Set(table.columns.map((c) => c.fieldKey));
  const field = children.find((c) => !used.has(c.fieldKey)) ?? children[0];
  const base: TableColumn = field
    ? createColumnFromField(field)
    : { columnId: '', headerText: '新列', fieldKey: '@rowNumber', widthWeight: 1, align: 'left', required: false, allowRowSplit: false };

  editBlock(table.blockId, 'table', (t) => {
    const column = { ...base };
    if (!column.columnId || t.columns.some((c) => c.columnId === column.columnId)) {
      column.columnId = newId('col');
    }
    t.columns.push(column);
    selectedColumnId.value = column.columnId;
  });
}

function removeColumn(): void {
  const table = selTable.value;
  const columnId = selectedColumnId.value;
  if (!table || !columnId) {
    return;
  }

  editBlock(table.blockId, 'table', (t) => {
    t.columns = t.columns.filter((c) => c.columnId !== columnId);
    t.summaryCells = t.summaryCells.filter((s) => s.columnId !== columnId);
  });
  selectedColumnId.value = null;
}

function moveColumn(delta: -1 | 1): void {
  const table = selTable.value;
  const columnId = selectedColumnId.value;
  if (!table || !columnId) {
    return;
  }

  editBlock(table.blockId, 'table', (t) => {
    moveItem(
      t.columns,
      t.columns.findIndex((c) => c.columnId === columnId),
      delta,
    );
  });
}

function addSummary(): void {
  const table = selTable.value;
  if (!table) {
    return;
  }

  const target = table.columns.find((c) => !table.summaryCells.some((s) => s.columnId === c.columnId)) ?? table.columns[0];
  if (!target) {
    return;
  }

  editBlock(table.blockId, 'table', (t) => {
    t.summaryCells.push({ columnId: target.columnId, label: '总计', align: 'right' });
  });
}

function editSummary(index: number, fn: (cell: TableBlock['summaryCells'][number]) => void, key: string): void {
  const table = selTable.value;
  if (!table) {
    return;
  }

  editBlock(
    table.blockId,
    'table',
    (t) => {
      const cell = t.summaryCells[index];
      if (cell) {
        fn(cell);
      }
    },
    `summary${index}:${key}`,
  );
}

function removeSummary(index: number): void {
  const table = selTable.value;
  if (!table) {
    return;
  }

  editBlock(table.blockId, 'table', (t) => {
    t.summaryCells.splice(index, 1);
  });
}

// ───────────── 主表字段与签字区 ─────────────

function removeGridItem(itemId: string): void {
  const grid = selGrid.value;
  if (grid) {
    editBlock(grid.blockId, 'fieldGrid', (g) => {
      g.items = g.items.filter((i) => i.itemId !== itemId);
    });
  }
}

function addSlot(): void {
  const sig = selSignature.value;
  if (sig) {
    const defaultPlacement: SignatureSlotPlacement = sig.layoutMode === 'splitColumns' ? 'left' : 'auto';
    editBlock(sig.blockId, 'signatureGrid', (s) => {
      s.slots.push({ slotId: newId('sig'), roleTitle: '新签字格', minHeightMm: 24, placement: defaultPlacement });
    });
  }
}

function removeSlot(slotId: string): void {
  const sig = selSignature.value;
  if (sig) {
    editBlock(sig.blockId, 'signatureGrid', (s) => {
      s.slots = s.slots.filter((slot) => slot.slotId !== slotId);
    });
  }
}

function slotBindingMode(slot: SignatureSlot): 'single' | 'collection' {
  if (slot.entriesFieldKey) {
    return 'collection';
  }
  if (slot.nameFieldKey || slot.dateFieldKey) {
    return 'single';
  }
  return slotBindingModeDraft.value[slot.slotId] ?? 'single';
}

function setSignatureSlotMode(slotId: string, mode: 'single' | 'collection'): void {
  slotBindingModeDraft.value = { ...slotBindingModeDraft.value, [slotId]: mode };
  editBlock(selSignature.value?.blockId, 'signatureGrid', (b) => {
    const target = b.slots.find((x) => x.slotId === slotId);
    if (!target) {
      return;
    }

    if (mode === 'collection') {
      delete target.nameFieldKey;
      delete target.dateFieldKey;
    } else {
      delete target.entriesFieldKey;
      delete target.entryNameField;
      delete target.entryDepartmentField;
      delete target.entryDateField;
    }
  });
}

function signatureCollectionFieldOptions() {
  const fields = scopedCollectionFields.value.length > 0 ? scopedCollectionFields.value : collectionFields.value;
  return [
    { label: '（未选择集合）', value: '' },
    ...fields.map((f) => ({ label: `${f.label}（${f.fieldKey}）`, value: f.fieldKey })),
  ];
}

function signatureEntrySubFieldOptions(slot: SignatureSlot, emptyLabel?: string) {
  const collections = scopedCollectionFields.value.length > 0 ? scopedCollectionFields.value : collectionFields.value;
  const dataset = collections.find((f) => f.fieldKey === slot.entriesFieldKey);
  const children = (dataset?.children ?? []).filter((c) => c.dataType !== 'collection');
  const options = children.map((c) => ({ label: `${c.label}（${c.fieldKey}）`, value: c.fieldKey }));
  return emptyLabel ? [{ label: emptyLabel, value: '' }, ...options] : options;
}

function updateSlotEntriesField(slotId: string, fieldKey: string): void {
  const collections = scopedCollectionFields.value.length > 0 ? scopedCollectionFields.value : collectionFields.value;
  const dataset = collections.find((f) => f.fieldKey === fieldKey);
  const childKeys = new Set((dataset?.children ?? []).map((c) => c.fieldKey));

  editBlock(selSignature.value?.blockId, 'signatureGrid', (b) => {
    const target = b.slots.find((x) => x.slotId === slotId);
    if (!target) {
      return;
    }

    delete target.nameFieldKey;
    delete target.dateFieldKey;
    if (!fieldKey) {
      delete target.entriesFieldKey;
      return;
    }

    target.entriesFieldKey = fieldKey;
    if (!target.entryNameField && childKeys.has('name')) {
      target.entryNameField = 'name';
    }
    if (!target.entryDepartmentField && childKeys.has('department')) {
      target.entryDepartmentField = 'department';
    }
    if (!target.entryDateField && childKeys.has('date')) {
      target.entryDateField = 'date';
    }
  });
}

function splitTopSlots(b: SignatureGridBlock): SignatureSlot[] {
  return b.slots.filter((s) => s.placement === 'top');
}

function splitLeftSlots(b: SignatureGridBlock): SignatureSlot[] {
  return b.slots.filter((s) => !s.placement || s.placement === 'auto' || s.placement === 'left');
}

function splitRightSlots(b: SignatureGridBlock): SignatureSlot[] {
  return b.slots.filter((s) => s.placement === 'right');
}

function slotCanvasSummary(slot: SignatureSlot): string {
  return slot.entriesFieldKey ? `${slot.roleTitle} · 多人(${slot.entriesFieldKey})` : slot.roleTitle;
}

function addCheckOption(): void {
  const check = selCheck.value;
  if (check) {
    editBlock(check.blockId, 'checkGroup', (c) => {
      c.options.push({ optionKey: newId('opt'), label: '新选项' });
    });
  }
}

function removeCheckOption(index: number): void {
  const check = selCheck.value;
  if (check) {
    editBlock(check.blockId, 'checkGroup', (c) => {
      c.options.splice(index, 1);
    });
  }
}

/** 画布中明细表示例行的单元格占位文字。 */
function sampleCell(column: TableColumn): string {
  return column.fieldKey === '@rowNumber' ? '1' : '{' + '{' + column.fieldKey + '}' + '}';
}

function imageSourceLabel(block: ImageBlock): string {
  return block.resourceKey ? block.resourceKey : '{' + (block.resourceKeyField ?? '') + '}';
}

function barcodeSourceLabel(block: BarcodeBlock): string {
  if (block.fieldKey) {
    return '{' + '{' + block.fieldKey + '}' + '}';
  }
  return block.valueTemplate || '（未设置内容）';
}

function onPagePresetChange(presetKey: string): void {
  if (presetKey === 'custom') {
    return;
  }
  commit((draft) => {
    draft.page = applyPageSizePreset(draft.page, presetKey);
  });
}

const ALIGN_OPTIONS: Array<{ value: TextAlign; label: string }> = [
  { value: 'left', label: '左对齐' },
  { value: 'center', label: '居中' },
  { value: 'right', label: '右对齐' },
];
</script>

<template>
  <section ref="rootEl" class="tenon-designer" :class="`is-${viewMode}`" data-testid="tenon-designer">
    <header class="tenon-designer__toolbar" data-testid="designer-toolbar">
      <div class="tenon-designer__tb-left">
        <slot name="toolbar-left" />
        <strong class="tenon-designer__name" data-testid="designer-template-name">{{ template.name }}</strong>
        <NTag
          v-if="revision !== undefined"
          size="small"
          type="info"
          :bordered="false"
          class="tabular-nums"
          data-testid="designer-revision"
          :data-revision="revision"
        >
          草稿 r{{ revision }}
        </NTag>
        <NTag
          v-if="bindingMode"
          size="small"
          :type="bindingMode === 'strict' ? 'warning' : 'default'"
          :bordered="false"
          data-testid="designer-binding-mode"
          :data-mode="bindingMode"
        >
          {{ bindingMode === 'strict' ? '校验：严格模式' : '校验：兼容模式' }}
        </NTag>
        <NTag v-if="errorCount > 0" size="small" type="error" :bordered="false" data-testid="designer-diag-count">
          {{ errorCount }} 项问题
        </NTag>
        <NTag v-if="warningCount > 0" size="small" type="warning" :bordered="false" data-testid="designer-warn-count">
          {{ warningCount }} 项提示
        </NTag>
      </div>

      <div class="tenon-designer__tb-center">
        <slot name="toolbar-center" />
      </div>

      <div class="tenon-designer__tb-right">
        <template v-if="!hideCreateActions">
          <NButton size="small" quaternary data-testid="designer-create-blank" @click="emit('create-blank')">
            <template #icon><NIcon :component="AddOutline" /></template>
            空白模板
          </NButton>
          <NButton size="small" quaternary data-testid="designer-duplicate" @click="emit('duplicate')">
            <template #icon><NIcon :component="CopyOutline" /></template>
            复制模板
          </NButton>
          <NDivider vertical />
        </template>

        <NTooltip trigger="hover">
          <template #trigger>
            <NButton size="small" quaternary data-testid="designer-undo" :disabled="!canUndo || readonly" @click="undo">
              <template #icon><NIcon :component="ArrowUndoOutline" /></template>
            </NButton>
          </template>
          撤销
        </NTooltip>
        <NTooltip trigger="hover">
          <template #trigger>
            <NButton size="small" quaternary data-testid="designer-redo" :disabled="!canRedo || readonly" @click="redo">
              <template #icon><NIcon :component="ArrowRedoOutline" /></template>
            </NButton>
          </template>
          重做
        </NTooltip>

        <NDivider vertical />

        <NSelect
          size="small"
          class="tenon-designer__sample-select"
          data-testid="designer-sample-select"
          :data-value="selectedSampleKey ?? ''"
          :value="selectedSampleKey ?? null"
          :options="sampleOptions"
          placeholder="选择预览数据"
          @update:value="(v: string) => emit('update:selectedSampleKey', v)"
        />
        <NButton
          size="small"
          type="primary"
          secondary
          data-testid="designer-preview"
          :loading="previewing"
          :disabled="previewing"
          @click="emit('preview')"
        >
          <template #icon><NIcon :component="PlayOutline" /></template>
          {{ previewing ? '生成中…' : '生成预览' }}
        </NButton>
        <NButton size="small" secondary data-testid="designer-save" :disabled="saving || readonly" @click="emit('save')">
          <template #icon><NIcon :component="SaveOutline" /></template>
          保存草稿
        </NButton>
        <NButton size="small" type="primary" data-testid="designer-publish" :disabled="saving || readonly" @click="emit('publish')">
          <template #icon><NIcon :component="CloudUploadOutline" /></template>
          发布版本
        </NButton>
      </div>
    </header>

    <div class="tenon-designer__body" :class="`mode-${viewMode}`">
      <!-- 左栏：字段字典 / 文档结构 -->
      <aside v-show="viewMode !== 'preview'" class="tenon-designer__left" data-testid="designer-left">
        <div class="tenon-designer__tabs" role="tablist">
          <button
            type="button"
            role="tab"
            class="seg-tab"
            data-testid="tab-fields"
            :aria-selected="leftTab === 'fields'"
            :class="{ active: leftTab === 'fields' }"
            @click="leftTab = 'fields'"
          >
            <NIcon :component="ListOutline" :size="14" />
            数据字段
          </button>
          <button
            type="button"
            role="tab"
            class="seg-tab"
            data-testid="tab-structure"
            :aria-selected="leftTab === 'structure'"
            :class="{ active: leftTab === 'structure' }"
            @click="leftTab = 'structure'"
          >
            <NIcon :component="LayersOutline" :size="14" />
            页面结构
          </button>
        </div>

        <div v-if="leftTab === 'fields'" class="tenon-designer__panel-scroll" data-testid="field-dictionary">
          <NInput
            v-model:value="fieldSearch"
            size="small"
            clearable
            placeholder="搜索字段名称或编码…"
            class="field-search"
          >
            <template #prefix><NIcon :component="SearchOutline" /></template>
          </NInput>
          <p class="hint">点击或拖拽字段到画布排版</p>

          <div v-if="filteredScalarFields.length > 0" class="panel-group-title">基础字段</div>
          <div class="tenon-designer__list">
            <div
              v-for="f in filteredScalarFields"
              :key="f.fieldKey"
              class="field-row"
              draggable="true"
              :data-testid="`field-${f.fieldKey}`"
              @dragstart="onFieldDragStart($event, f)"
            >
              <div class="field-row__head">
                <strong class="field-row__label">{{ f.label }}</strong>
                <NTag size="tiny" :bordered="false">{{ f.dataType }}</NTag>
              </div>
              <small class="field-row__meta">{{ f.fieldKey }}<template v-if="f.unit"> · {{ f.unit }}</template></small>
              <small v-if="f.sampleValue" class="field-row__sample">示例：{{ f.sampleValue }}</small>
              <NButton
                size="tiny"
                secondary
                type="primary"
                block
                :data-testid="`add-field-${f.fieldKey}`"
                :disabled="readonly"
                @click="addFieldToDocument(f)"
              >
                <template #icon><NIcon :component="AddOutline" /></template>
                添加到画布
              </NButton>
            </div>
          </div>

          <div v-if="filteredCollectionFields.length > 0" class="panel-group-title">列表字段</div>
          <div class="tenon-designer__list">
            <div
              v-for="f in filteredCollectionFields"
              :key="f.fieldKey"
              class="field-row collection"
              draggable="true"
              :data-testid="`field-${f.fieldKey}`"
              @dragstart="onFieldDragStart($event, f)"
            >
              <div class="field-row__head">
                <strong class="field-row__label">{{ f.label }}</strong>
                <NTag size="tiny" type="info" :bordered="false">集合</NTag>
              </div>
              <small class="field-row__meta">{{ f.fieldKey }}</small>
              <ul v-if="(f.children ?? []).length > 0" class="children">
                <li v-for="c in f.children ?? []" :key="c.fieldKey">{{ c.label }}（{{ c.fieldKey }}）</li>
              </ul>
              <div class="col-actions">
                <NButton
                  size="tiny"
                  secondary
                  type="primary"
                  :data-testid="`add-collection-${f.fieldKey}`"
                  :disabled="readonly"
                  @click="addFieldToDocument(f)"
                >
                  + 明细表
                </NButton>
                <NButton
                  size="tiny"
                  secondary
                  :data-testid="`add-group-${f.fieldKey}`"
                  :disabled="readonly"
                  @click="addBlock(createGroupFromCollection(f))"
                >
                  + 分组
                </NButton>
              </div>
            </div>
          </div>
        </div>

        <div v-else class="tenon-designer__panel-scroll" data-testid="document-structure">
          <div class="panel-group-title">插入区块</div>
          <div class="quick-add">
            <NButton size="tiny" secondary data-testid="add-title" :disabled="readonly" @click="addBlock(createTitleBlock())">
              <template #icon><NIcon :component="ReaderOutline" /></template>
              标题
            </NButton>
            <NButton size="tiny" secondary data-testid="add-paragraph" :disabled="readonly" @click="addBlock(createParagraphBlock())">
              <template #icon><NIcon :component="DocumentTextOutline" /></template>
              段落
            </NButton>
            <NButton size="tiny" secondary data-testid="add-fieldgrid" :disabled="readonly" @click="addBlock(createFieldGridBlock())">
              <template #icon><NIcon :component="GridOutline" /></template>
              主表字段
            </NButton>
            <NButton size="tiny" secondary data-testid="add-image" :disabled="readonly" @click="addBlock(createImageBlock())">
              <template #icon><NIcon :component="ImageOutline" /></template>
              图片
            </NButton>
            <NButton
              size="tiny"
              secondary
              data-testid="add-barcode"
              :disabled="readonly"
              @click="addBlock(createBarcodeBlock(firstStringFieldKey))"
            >
              <template #icon><NIcon :component="BarcodeOutline" /></template>
              条形码
            </NButton>
            <NButton
              size="tiny"
              secondary
              data-testid="add-qrcode"
              :disabled="readonly"
              @click="addBlock(createQrCodeBlock(firstStringFieldKey))"
            >
              <template #icon><NIcon :component="QrCodeOutline" /></template>
              二维码
            </NButton>
            <NButton
              size="tiny"
              secondary
              data-testid="add-checkgroup"
              :disabled="readonly"
              @click="addBlock(createCheckGroupBlock(scalarFields[0]?.fieldKey ?? ''))"
            >
              <template #icon><NIcon :component="CheckboxOutline" /></template>
              勾选组
            </NButton>
            <NButton size="tiny" secondary data-testid="add-signature" :disabled="readonly" @click="addBlock(createSignatureGridBlock())">
              <template #icon><NIcon :component="CreateOutline" /></template>
              签字区
            </NButton>
          </div>

          <div class="panel-group-title">页面与区块树</div>
          <div class="tree-list">
            <button
              type="button"
              class="tree-item"
              :class="{
                active: selectedBlockId === null,
                error: errorBlockIds.has('page-settings') || errorBlockIds.has('page-header') || errorBlockIds.has('page-footer'),
              }"
              data-testid="tree-page"
              @click="selectPage"
            >
              <NIcon :component="DocumentOutline" :size="14" />
              <span>页面与页眉页脚</span>
            </button>
            <div v-for="entry in flatTreeBlocks" :key="entry.block.blockId" class="tree-group" :style="{ paddingLeft: `${entry.depth * 14}px` }">
              <button
                type="button"
                class="tree-item"
                :class="{
                  active: selectedBlockId === entry.block.blockId && !selectedColumnId,
                  error: errorBlockIds.has(entry.block.blockId),
                }"
                :data-testid="`tree-block-${entry.block.blockId}`"
                @click="selectBlock(entry.block.blockId)"
              >
                <span class="tree-kind">{{ BLOCK_KIND_LABEL[entry.block.kind] }}</span>
                <span class="tree-label">{{ entry.block.label }}</span>
              </button>
              <div v-if="selectedBlockId === entry.block.blockId" class="tree-actions">
                <NButton size="tiny" quaternary data-testid="block-up" :disabled="entry.index === 0 || readonly" @click="moveBlock(entry.block.blockId, -1)">
                  上移
                </NButton>
                <NButton size="tiny" quaternary data-testid="block-down" :disabled="entry.index === entry.siblingCount - 1 || readonly" @click="moveBlock(entry.block.blockId, 1)">
                  下移
                </NButton>
                <NButton size="tiny" quaternary type="error" data-testid="block-remove" :disabled="readonly" @click="removeBlock(entry.block.blockId)">
                  删除
                </NButton>
              </div>
              <template v-if="entry.block.kind === 'table'">
                <button
                  v-for="c in entry.block.columns"
                  :key="c.columnId"
                  type="button"
                  class="tree-item child"
                  :class="{
                    active: selectedColumnId === c.columnId && selectedBlockId === entry.block.blockId,
                    error: errorColumnKeys.has(`${entry.block.blockId}:${c.columnId}`),
                  }"
                  :data-testid="`tree-col-${c.columnId}`"
                  @click="selectBlock(entry.block.blockId, c.columnId)"
                >
                  列：{{ c.headerText }}
                </button>
              </template>
            </div>
          </div>
        </div>
      </aside>

      <!-- 中栏：版面画布 -->
      <main v-show="viewMode !== 'preview'" class="tenon-designer__canvas-wrap">
        <div class="canvas-meta-bar" data-testid="canvas-meta-bar">
          <span>{{ pageSizeBadgeLabel }} · {{ template.page.orientation === 'portrait' ? '纵向' : '横向' }} {{ effectivePageWidthMm }} × {{ effectivePageHeightMm }} mm</span>
          <span>边距 {{ template.page.marginTopMm }}/{{ template.page.marginRightMm }}/{{ template.page.marginBottomMm }}/{{ template.page.marginLeftMm }} mm</span>
        </div>
        <div
          class="paper"
          :class="{ 'is-landscape': template.page.orientation === 'landscape' }"
          :style="paperCustomStyle"
          data-testid="designer-canvas"
          @dragover.prevent
          @drop="onCanvasDrop"
          @click.self="selectPage"
        >
          <div
            v-if="template.header"
            class="band band-header"
            :class="{
              'has-error': errorBlockIds.has('page-header'),
              'has-warning': !errorBlockIds.has('page-header') && warningBlockIds.has('page-header'),
            }"
            data-testid="canvas-header"
          >
            <span
              class="band-cell band-cell--left"
              :class="{ 'has-error': errorColumnKeys.has('page-header:left') }"
              @click.stop="focusBandEditor('header', 'leftText')"
            >{{ template.header.leftText }}</span>
            <span
              class="band-cell band-cell--center"
              :class="{ 'has-error': errorColumnKeys.has('page-header:center') }"
              @click.stop="focusBandEditor('header', 'centerText')"
            >{{ template.header.centerText }}</span>
            <span
              class="band-cell band-cell--right"
              :class="{ 'has-error': errorColumnKeys.has('page-header:right') }"
              @click.stop="focusBandEditor('header', 'rightText')"
            >{{ template.header.rightText }}</span>
          </div>

          <div v-if="template.blocks.length === 0" class="canvas-empty" data-testid="canvas-empty">
            <NEmpty description="从左侧选择字段或组件，拖拽到此处开始设计" />
          </div>

          <div
            v-for="(b, bIdx) in template.blocks"
            :key="b.blockId"
            class="block"
            :class="{
              selected: selectedBlockId === b.blockId,
              'has-error': errorBlockIds.has(b.blockId),
              'has-warning': !errorBlockIds.has(b.blockId) && warningBlockIds.has(b.blockId),
            }"
            :data-testid="`canvas-block-${b.blockId}`"
            :data-kind="b.kind"
            @click.stop="selectBlock(b.blockId)"
          >
            <div class="block-floating-bar">
              <span class="block-floating-tag">{{ BLOCK_KIND_LABEL[b.kind] }}</span>
              <button
                type="button"
                class="mini-icon-btn"
                title="上移"
                :disabled="bIdx === 0 || readonly"
                @click.stop="moveBlock(b.blockId, -1)"
              >
                <NIcon :component="ArrowUpOutline" :size="12" />
              </button>
              <button
                type="button"
                class="mini-icon-btn"
                title="下移"
                :disabled="bIdx === template.blocks.length - 1 || readonly"
                @click.stop="moveBlock(b.blockId, 1)"
              >
                <NIcon :component="ArrowDownOutline" :size="12" />
              </button>
              <button
                type="button"
                class="mini-icon-btn danger"
                title="删除"
                :disabled="readonly"
                @click.stop="removeBlock(b.blockId)"
              >
                <NIcon :component="TrashOutline" :size="12" />
              </button>
            </div>

            <template v-if="b.kind === 'title'">
              <h3 :style="{ textAlign: b.align, fontWeight: b.bold ? 700 : 400 }">{{ b.textTemplate }}</h3>
            </template>
            <template v-else-if="b.kind === 'paragraph'">
              <p>{{ b.textTemplate }}</p>
            </template>
            <template v-else-if="b.kind === 'fieldGrid'">
              <div class="grid" :style="{ gridTemplateColumns: `repeat(${Math.max(1, b.columns)}, 1fr)` }">
                <span v-for="i in b.items" :key="i.itemId" :class="{ 'has-error': errorColumnKeys.has(`${b.blockId}:${i.itemId}`) }">
                  {{ i.label }}：<em>{{ i.fieldKey }}</em>
                </span>
                <span v-if="b.items.length === 0" class="empty">尚未添加字段</span>
              </div>
            </template>
            <template v-else-if="b.kind === 'table'">
              <div class="table">
                <div class="row head">
                  <button
                    v-for="c in b.columns"
                    :key="c.columnId"
                    type="button"
                    class="cell"
                    :class="{
                      selected: selectedBlockId === b.blockId && selectedColumnId === c.columnId,
                      'has-error': errorColumnKeys.has(`${b.blockId}:${c.columnId}`),
                    }"
                    :style="{ flex: `${c.widthWeight} 1 0` }"
                    :data-testid="`canvas-col-${c.columnId}`"
                    :data-width-weight="c.widthWeight"
                    @click.stop="selectBlock(b.blockId, c.columnId)"
                  >
                    {{ c.headerText }}
                  </button>
                </div>
                <div class="row sample">
                  <span v-for="c in b.columns" :key="c.columnId" class="cell" :style="{ flex: `${c.widthWeight} 1 0`, textAlign: c.align }">
                    {{ sampleCell(c) }}
                  </span>
                </div>
                <div v-if="b.summaryCells.length > 0" class="row foot">
                  <span v-for="c in b.columns" :key="c.columnId" class="cell" :style="{ flex: `${c.widthWeight} 1 0`, textAlign: 'right' }">
                    {{ b.summaryCells.find((s) => s.columnId === c.columnId)?.label ?? '' }}
                  </span>
                </div>
              </div>
            </template>
            <template v-else-if="b.kind === 'signatureGrid'">
              <div v-if="b.headerTextTemplate" class="sig-header-note">{{ b.headerTextTemplate }}</div>
              <div v-if="b.layoutMode === 'splitColumns'" class="sig-split">
                <div v-if="splitTopSlots(b).length > 0" class="sig-top-row">
                  <span v-for="s in splitTopSlots(b)" :key="s.slotId" class="slot">{{ slotCanvasSummary(s) }}</span>
                </div>
                <div
                  class="sig-columns"
                  :style="{ gridTemplateColumns: `${b.leftColumnWeight ?? 1}fr ${b.rightColumnWeight ?? 1}fr` }"
                >
                  <div class="sig-col-group" :style="{ gridTemplateColumns: `repeat(${Math.max(1, b.leftColumns ?? 1)}, 1fr)` }">
                    <span v-for="s in splitLeftSlots(b)" :key="s.slotId" class="slot">{{ slotCanvasSummary(s) }}</span>
                  </div>
                  <div class="sig-col-group" :style="{ gridTemplateColumns: `repeat(${Math.max(1, b.rightColumns ?? 1)}, 1fr)` }">
                    <span v-for="s in splitRightSlots(b)" :key="s.slotId" class="slot">{{ slotCanvasSummary(s) }}</span>
                  </div>
                </div>
              </div>
              <div v-else class="grid" :style="{ gridTemplateColumns: `repeat(${Math.max(1, b.columns)}, 1fr)` }">
                <span v-for="s in b.slots" :key="s.slotId" class="slot">{{ slotCanvasSummary(s) }}</span>
              </div>
            </template>
            <template v-else-if="b.kind === 'image'">
              <div class="image-placeholder" :style="{ textAlign: b.align }">
                <span class="image-box">图片 · {{ imageSourceLabel(b) }}（{{ b.widthMm }}×{{ b.heightMm }}mm）</span>
                <small v-if="b.captionTemplate">{{ b.captionTemplate }}</small>
              </div>
            </template>
            <template v-else-if="b.kind === 'barcode'">
              <div class="image-placeholder" :style="{ textAlign: b.align }">
                <span class="barcode-box" :data-symbology="b.symbology">
                  <NIcon :component="b.symbology === 'qrCode' ? QrCodeOutline : BarcodeOutline" :size="15" />
                  <span>{{ b.symbology === 'qrCode' ? 'QR 二维码' : 'Code 128' }} · {{ barcodeSourceLabel(b) }}（{{ b.widthMm }}×{{ b.heightMm }}mm）</span>
                </span>
                <small v-if="b.captionTemplate">{{ b.captionTemplate }}</small>
              </div>
            </template>
            <template v-else-if="b.kind === 'checkGroup'">
              <div class="check-preview">
                <strong>{{ b.label }}：</strong>
                <div class="grid" :style="{ gridTemplateColumns: `repeat(${Math.max(1, b.columns)}, 1fr)` }">
                  <span v-for="o in b.options" :key="o.optionKey">☐ {{ o.label }}</span>
                </div>
              </div>
            </template>
            <template v-else-if="b.kind === 'group'">
              <div class="group-box">
                <div class="group-head">{{ b.headerTemplate || `分组：${b.datasetKey}` }}</div>
                <div
                  v-for="child in b.children"
                  :key="child.blockId"
                  class="block child-block"
                  :class="{
                    selected: selectedBlockId === child.blockId,
                    'has-error': errorBlockIds.has(child.blockId),
                    'has-warning': !errorBlockIds.has(child.blockId) && warningBlockIds.has(child.blockId),
                  }"
                  :data-testid="`canvas-block-${child.blockId}`"
                  :data-kind="child.kind"
                  @click.stop="selectBlock(child.blockId)"
                >
                  <template v-if="child.kind === 'table'">
                    <div class="table">
                      <div class="row head">
                        <button
                          v-for="c in child.columns"
                          :key="c.columnId"
                          type="button"
                          class="cell"
                          :class="{
                            selected: selectedBlockId === child.blockId && selectedColumnId === c.columnId,
                            'has-error': errorColumnKeys.has(`${child.blockId}:${c.columnId}`),
                          }"
                          :style="{ flex: `${c.widthWeight} 1 0` }"
                          :data-testid="`canvas-col-${c.columnId}`"
                          :data-width-weight="c.widthWeight"
                          @click.stop="selectBlock(child.blockId, c.columnId)"
                        >
                          {{ c.headerText }}
                        </button>
                      </div>
                      <div class="row sample">
                        <span v-for="c in child.columns" :key="c.columnId" class="cell" :style="{ flex: `${c.widthWeight} 1 0`, textAlign: c.align }">
                          {{ sampleCell(c) }}
                        </span>
                      </div>
                    </div>
                  </template>
                  <template v-else>
                    <span>{{ BLOCK_KIND_LABEL[child.kind] }}：{{ child.label }}</span>
                  </template>
                </div>
                <div v-if="b.footerTemplate" class="group-foot">{{ b.footerTemplate }}</div>
              </div>
            </template>
          </div>

          <div
            v-if="template.footer"
            class="band band-footer"
            :class="{
              'has-error': errorBlockIds.has('page-footer'),
              'has-warning': !errorBlockIds.has('page-footer') && warningBlockIds.has('page-footer'),
            }"
            data-testid="canvas-footer"
          >
            <span
              class="band-cell band-cell--left"
              :class="{ 'has-error': errorColumnKeys.has('page-footer:left') }"
              @click.stop="focusBandEditor('footer', 'leftText')"
            >{{ template.footer.leftText }}</span>
            <span
              class="band-cell band-cell--center"
              :class="{ 'has-error': errorColumnKeys.has('page-footer:center') }"
              @click.stop="focusBandEditor('footer', 'centerText')"
            >{{ template.footer.centerText }}</span>
            <span
              class="band-cell band-cell--right"
              :class="{ 'has-error': errorColumnKeys.has('page-footer:right') }"
              @click.stop="focusBandEditor('footer', 'rightText')"
            >{{ template.footer.rightText }}</span>
          </div>
        </div>
      </main>

      <!-- 右栏：属性检查器 -->
      <aside v-show="viewMode !== 'preview'" class="tenon-designer__right" data-testid="designer-properties">
        <div class="prop-header">
          <span class="prop-header__title">{{ selectedBlock === null ? '页面与页眉页脚' : BLOCK_KIND_LABEL[selectedBlock.kind] }}</span>
          <NTag v-if="selectedBlock" size="tiny" :bordered="false" class="tabular-nums">{{ selectedBlock.blockId }}</NTag>
        </div>

        <div class="tenon-designer__panel-scroll prop-body">
          <template v-if="selectedBlock === null">
            <div
              class="prop-section"
              :class="{ 'has-error': errorBlockIds.has('page-settings') }"
              data-testid="prop-section-page"
            >
              <div class="prop-section__title">基础设置</div>
              <div class="prop-field">
                <span class="prop-label">模板名称</span>
                <NInput
                  size="small"
                  :input-props="testIdProps('prop-template-name')"
                  :value="template.name"
                  :disabled="readonly"
                  @update:value="(v: string) => commit((d) => { d.name = v; }, 'name')"
                />
              </div>
              <div class="prop-field">
                <span class="prop-label">纸张规格</span>
                <NSelect
                  size="small"
                  data-testid="prop-page-preset"
                  :data-value="currentPagePresetKey"
                  :value="currentPagePresetKey"
                  :options="pageSizePresetOptions"
                  :disabled="readonly"
                  @update:value="onPagePresetChange"
                />
              </div>
              <div class="prop-grid-2">
                <div class="prop-field">
                  <span class="prop-label">纸张宽度 (mm)</span>
                  <NInputNumber
                    size="small"
                    :min="20"
                    :max="2000"
                    :step="1"
                    :show-button="false"
                    :input-props="testIdProps('prop-page-width')"
                    :value="template.page.widthMm"
                    :disabled="readonly"
                    @update:value="(v: number | null) => commit((d) => { if (v !== null && Number.isFinite(v)) d.page.widthMm = Math.max(20, Math.min(2000, Number(v.toFixed(1)))); }, 'pageW')"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">纸张高度 (mm)</span>
                  <NInputNumber
                    size="small"
                    :min="20"
                    :max="2000"
                    :step="1"
                    :show-button="false"
                    :input-props="testIdProps('prop-page-height')"
                    :value="template.page.heightMm"
                    :disabled="readonly"
                    @update:value="(v: number | null) => commit((d) => { if (v !== null && Number.isFinite(v)) d.page.heightMm = Math.max(20, Math.min(2000, Number(v.toFixed(1)))); }, 'pageH')"
                  />
                </div>
              </div>
              <div class="prop-field">
                <span class="prop-label">纸张方向</span>
                <NSelect
                  size="small"
                  data-testid="prop-orientation"
                  :data-value="template.page.orientation"
                  :value="template.page.orientation"
                  :options="orientationOptions"
                  :disabled="readonly"
                  @update:value="(v: 'portrait' | 'landscape') => commit((d) => { d.page.orientation = v; })"
                />
              </div>
              <div class="prop-grid-2">
                <div v-for="m in MARGIN_FIELDS" :key="m.key" class="prop-field">
                  <span class="prop-label">{{ m.label }}</span>
                  <NInputNumber
                    size="small"
                    :min="0"
                    :step="1"
                    :show-button="false"
                    :input-props="testIdProps(`prop-${m.key}`)"
                    :value="template.page[m.key]"
                    :disabled="readonly"
                    @update:value="(v: number | null) => commit((d) => { if (v !== null) d.page[m.key] = v; }, m.key)"
                  />
                </div>
              </div>
            </div>

            <div
              class="prop-section"
              :class="{ 'has-error': errorBlockIds.has('page-header') }"
              data-testid="prop-section-header"
            >
              <div class="prop-section__head-row">
                <div class="prop-section__title">页眉设置</div>
                <span class="band-active-hint" data-testid="header-active-target">
                  当前区域：{{ BAND_SIDE_LABEL[activeHeaderSide] }}
                </span>
              </div>
              <div class="prop-grid-2">
                <div class="prop-field">
                  <span class="prop-label">字号 (pt)</span>
                  <NInputNumber
                    size="small"
                    :min="5"
                    :max="36"
                    :step="0.5"
                    :show-button="false"
                    :input-props="testIdProps('prop-header-fontsize')"
                    :value="template.header?.fontSizePt ?? 8.5"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBandNumber('header', 'fontSizePt', v)"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">区域高度 (mm)</span>
                  <NInputNumber
                    size="small"
                    :min="4"
                    :max="80"
                    :step="0.5"
                    :show-button="false"
                    :input-props="testIdProps('prop-header-height')"
                    :value="template.header?.heightMm ?? 8"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBandNumber('header', 'heightMm', v)"
                  />
                </div>
              </div>
              <div class="band-insert-bar">
                <NSelect
                  size="small"
                  data-testid="prop-header-insert-field"
                  :virtual-scroll="false"
                  :value="headerInsertField"
                  :options="rootScalarFieldOptions"
                  placeholder="在当前位置插入字段..."
                  :disabled="readonly || rootScalarFieldOptions.length === 0"
                  @update:value="(v: string | null) => onInsertBandField('header', v)"
                />
                <div class="band-insert-vars">
                  <NButton size="tiny" secondary data-testid="prop-header-insert-page" :disabled="readonly" @click="insertIntoBand('header', '{page}')">
                    + 页码 {page}
                  </NButton>
                  <NButton size="tiny" secondary data-testid="prop-header-insert-total" :disabled="readonly" @click="insertIntoBand('header', '{totalPages}')">
                    + 总页数 {totalPages}
                  </NButton>
                  <NButton size="tiny" secondary data-testid="prop-header-fill" :disabled="readonly" @click="fillPageNumber('header')">
                    插入页码
                  </NButton>
                </div>
              </div>
              <div
                v-for="side in BAND_SIDES"
                :key="`header-${side.key}`"
                class="prop-field band-region-field"
                :class="{
                  'is-focused-region': focusedBandTarget === `page-header:${side.short}`,
                  'has-error': errorColumnKeys.has(`page-header:${side.short}`),
                  'has-warning': !errorColumnKeys.has(`page-header:${side.short}`) && warningColumnKeys.has(`page-header:${side.short}`),
                }"
                :data-testid="`band-field-page-header-${side.short}`"
                @focusin="captureBandCursor('header', side.key, $event)"
                @keyup="captureBandCursor('header', side.key, $event)"
                @mouseup="captureBandCursor('header', side.key, $event)"
              >
                <span class="prop-label">页眉{{ side.label }}</span>
                <NInput
                  size="small"
                  type="textarea"
                  :autosize="{ minRows: 1, maxRows: 4 }"
                  :input-props="testIdProps(`prop-header-${side.short}`)"
                  :value="template.header?.[side.key] ?? ''"
                  placeholder="可输入静态文字、换行，或插入 {{字段}} 与 {page}"
                  :disabled="readonly"
                  @update:value="(v: string) => editBand('header', side.key, v)"
                />
              </div>
            </div>

            <div
              class="prop-section"
              :class="{ 'has-error': errorBlockIds.has('page-footer') }"
              data-testid="prop-section-footer"
            >
              <div class="prop-section__head-row">
                <div class="prop-section__title">页脚设置</div>
                <span class="band-active-hint" data-testid="footer-active-target">
                  当前区域：{{ BAND_SIDE_LABEL[activeFooterSide] }}
                </span>
              </div>
              <div class="prop-grid-2">
                <div class="prop-field">
                  <span class="prop-label">字号 (pt)</span>
                  <NInputNumber
                    size="small"
                    :min="5"
                    :max="36"
                    :step="0.5"
                    :show-button="false"
                    :input-props="testIdProps('prop-footer-fontsize')"
                    :value="template.footer?.fontSizePt ?? 8.5"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBandNumber('footer', 'fontSizePt', v)"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">区域高度 (mm)</span>
                  <NInputNumber
                    size="small"
                    :min="4"
                    :max="80"
                    :step="0.5"
                    :show-button="false"
                    :input-props="testIdProps('prop-footer-height')"
                    :value="template.footer?.heightMm ?? 8"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBandNumber('footer', 'heightMm', v)"
                  />
                </div>
              </div>
              <div class="band-insert-bar">
                <NSelect
                  size="small"
                  data-testid="prop-footer-insert-field"
                  :virtual-scroll="false"
                  :value="footerInsertField"
                  :options="rootScalarFieldOptions"
                  placeholder="在当前位置插入字段..."
                  :disabled="readonly || rootScalarFieldOptions.length === 0"
                  @update:value="(v: string | null) => onInsertBandField('footer', v)"
                />
                <div class="band-insert-vars">
                  <NButton size="tiny" secondary data-testid="prop-footer-insert-page" :disabled="readonly" @click="insertIntoBand('footer', '{page}')">
                    + 页码 {page}
                  </NButton>
                  <NButton size="tiny" secondary data-testid="prop-footer-insert-total" :disabled="readonly" @click="insertIntoBand('footer', '{totalPages}')">
                    + 总页数 {totalPages}
                  </NButton>
                  <NButton size="tiny" secondary data-testid="prop-footer-fill" :disabled="readonly" @click="fillPageNumber('footer')">
                    插入页码
                  </NButton>
                </div>
              </div>
              <div
                v-for="side in BAND_SIDES"
                :key="`footer-${side.key}`"
                class="prop-field band-region-field"
                :class="{
                  'is-focused-region': focusedBandTarget === `page-footer:${side.short}`,
                  'has-error': errorColumnKeys.has(`page-footer:${side.short}`),
                  'has-warning': !errorColumnKeys.has(`page-footer:${side.short}`) && warningColumnKeys.has(`page-footer:${side.short}`),
                }"
                :data-testid="`band-field-page-footer-${side.short}`"
                @focusin="captureBandCursor('footer', side.key, $event)"
                @keyup="captureBandCursor('footer', side.key, $event)"
                @mouseup="captureBandCursor('footer', side.key, $event)"
              >
                <span class="prop-label">页脚{{ side.label }}</span>
                <NInput
                  size="small"
                  type="textarea"
                  :autosize="{ minRows: 1, maxRows: 4 }"
                  :input-props="testIdProps(`prop-footer-${side.short}`)"
                  :value="template.footer?.[side.key] ?? ''"
                  placeholder="可输入静态文字、换行，或插入 {{字段}} 与 {page}"
                  :disabled="readonly"
                  @update:value="(v: string) => editBand('footer', side.key, v)"
                />
              </div>
            </div>
          </template>

          <template v-else>
            <div class="prop-section">
              <div class="prop-field">
                <span class="prop-label">区块名称</span>
                <NInput
                  size="small"
                  :input-props="testIdProps('prop-block-label')"
                  :value="selectedBlock.label"
                  :disabled="readonly"
                  @update:value="(v: string) => commit((d) => { const b = findBlockLocation(d.blocks, selectedBlock?.blockId ?? null)?.block; if (b) b.label = v; }, selectedBlock ? `${selectedBlock.blockId}:label` : undefined)"
                />
              </div>
            </div>

            <div v-if="selText" class="prop-section">
              <div class="prop-section__title">文本与排版</div>
              <div class="prop-field">
                <span class="prop-label">文本内容</span>
                <NInput
                  type="textarea"
                  size="small"
                  :rows="3"
                  :input-props="testIdProps('prop-text')"
                  :value="selText.textTemplate"
                  :disabled="readonly"
                  @update:value="(v: string) => commit((d) => { const b = findBlockLocation(d.blocks, selText?.blockId ?? null)?.block; if (b && (b.kind === 'title' || b.kind === 'paragraph')) b.textTemplate = v; }, selText ? `${selText.blockId}:text` : undefined)"
                />
              </div>
              <div class="prop-field">
                <span class="prop-label">字号 (pt)</span>
                <NInputNumber
                  size="small"
                  :min="6"
                  :max="48"
                  :input-props="testIdProps('prop-fontsize')"
                  :value="selText.fontSizePt"
                  :disabled="readonly"
                  @update:value="(v: number | null) => commit((d) => { const b = findBlockLocation(d.blocks, selText?.blockId ?? null)?.block; if (b && (b.kind === 'title' || b.kind === 'paragraph') && v !== null) b.fontSizePt = v; }, selText ? `${selText.blockId}:size` : undefined)"
                />
              </div>
              <template v-if="selText.kind === 'title'">
                <div class="prop-field">
                  <span class="prop-label">对齐方式</span>
                  <NButtonGroup size="small" data-testid="prop-align" :data-value="selText.align">
                    <NButton
                      v-for="o in ALIGN_OPTIONS"
                      :key="o.value"
                      :type="selText.align === o.value ? 'primary' : 'default'"
                      :secondary="selText.align === o.value"
                      :disabled="readonly"
                      @click="editBlock(selText?.blockId, 'title', (b) => { b.align = o.value; })"
                    >
                      {{ o.label }}
                    </NButton>
                  </NButtonGroup>
                </div>
                <div class="prop-switch-row">
                  <span>文字加粗</span>
                  <NSwitch
                    size="small"
                    data-testid="prop-bold"
                    :value="selText.bold"
                    :disabled="readonly"
                    @update:value="(v: boolean) => editBlock(selText?.blockId, 'title', (b) => { b.bold = v; })"
                  />
                </div>
              </template>
              <div class="prop-switch-row">
                <span>与下方内容保持同页</span>
                <NSwitch
                  size="small"
                  data-testid="prop-keepwithnext"
                  :value="selText.keepWithNext"
                  :disabled="readonly"
                  @update:value="(v: boolean) => commit((d) => { const b = findBlockLocation(d.blocks, selText?.blockId ?? null)?.block; if (b && (b.kind === 'title' || b.kind === 'paragraph')) b.keepWithNext = v; })"
                />
              </div>
            </div>

            <div v-if="selGrid" class="prop-section">
              <div class="prop-section__title">网格字段</div>
              <div class="prop-field">
                <span class="prop-label">列数</span>
                <NInputNumber
                  size="small"
                  :min="1"
                  :max="4"
                  :input-props="testIdProps('prop-grid-columns')"
                  :value="selGrid.columns"
                  :disabled="readonly"
                  @update:value="(v: number | null) => editBlock(selGrid?.blockId, 'fieldGrid', (b) => { if (v !== null) b.columns = Math.max(1, Math.trunc(v)); }, 'columns')"
                />
              </div>
              <div v-for="item in selGrid.items" :key="item.itemId" class="sub-card" :data-testid="`grid-item-${item.itemId}`">
                <div class="prop-field">
                  <span class="prop-label">显示标签</span>
                  <NInput
                    size="small"
                    :value="item.label"
                    :disabled="readonly"
                    @update:value="(v: string) => editBlock(selGrid?.blockId, 'fieldGrid', (b) => { const i = b.items.find((x) => x.itemId === item.itemId); if (i) i.label = v; }, `${item.itemId}:label`)"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">绑定字段</span>
                  <NSelect
                    size="small"
                    :value="item.fieldKey"
                    :options="scopedScalarOptions"
                    :disabled="readonly"
                    @update:value="(v: string) => editBlock(selGrid?.blockId, 'fieldGrid', (b) => { const i = b.items.find((x) => x.itemId === item.itemId); if (i) i.fieldKey = v; })"
                  />
                </div>
                <div class="prop-grid-2">
                  <div class="prop-field">
                    <span class="prop-label">小数位</span>
                    <NInputNumber
                      size="small"
                      :min="0"
                      :max="10"
                      :show-button="false"
                      :value="item.format?.decimals ?? null"
                      :disabled="readonly"
                      @update:value="(v: number | null) => editBlock(selGrid?.blockId, 'fieldGrid', (b) => { const i = b.items.find((x) => x.itemId === item.itemId); if (i) setOptionalFormat(i, { decimals: optNum(v) }); }, `${item.itemId}:decimals`)"
                    />
                  </div>
                  <div class="prop-switch-row compact">
                    <span>必填</span>
                    <NSwitch
                      size="small"
                      :value="item.required"
                      :disabled="readonly"
                      @update:value="(v: boolean) => editBlock(selGrid?.blockId, 'fieldGrid', (b) => { const i = b.items.find((x) => x.itemId === item.itemId); if (i) i.required = v; })"
                    />
                  </div>
                </div>
                <NButton size="tiny" quaternary type="error" :disabled="readonly" @click="removeGridItem(item.itemId)">
                  移除此字段
                </NButton>
              </div>
            </div>

            <template v-if="selTable">
              <div class="prop-section">
                <div class="prop-section__title">表格绑定与分页</div>
                <div class="prop-field">
                  <span class="prop-label">数据集合</span>
                  <NSelect
                    size="small"
                    data-testid="prop-dataset"
                    :data-value="selTable.datasetKey"
                    :value="selTable.datasetKey"
                    :options="scopedCollectionOptions"
                    :disabled="readonly"
                    @update:value="(v: string) => editBlock(selTable?.blockId, 'table', (b) => { b.datasetKey = v; })"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">行标识字段</span>
                  <NSelect
                    size="small"
                    data-testid="prop-row-key"
                    :data-value="selTable.rowKeyField ?? ''"
                    :value="selTable.rowKeyField ?? ''"
                    :options="tableRowKeyOptions(selTable)"
                    :disabled="readonly"
                    @update:value="(v: string) => editBlock(selTable?.blockId, 'table', (b) => { if (v) b.rowKeyField = v; else delete b.rowKeyField; })"
                  />
                </div>
                <div class="prop-switch-row">
                  <span>续页重复表头</span>
                  <NSwitch
                    size="small"
                    data-testid="prop-repeat-header"
                    :value="selTable.repeatHeaderOnPages"
                    :disabled="readonly"
                    @update:value="(v: boolean) => editBlock(selTable?.blockId, 'table', (b) => { b.repeatHeaderOnPages = v; })"
                  />
                </div>
                <div class="prop-switch-row">
                  <span>表头与首行同页</span>
                  <NSwitch
                    size="small"
                    data-testid="prop-keep-header"
                    :value="selTable.keepHeaderWithFirstRow"
                    :disabled="readonly"
                    @update:value="(v: boolean) => editBlock(selTable?.blockId, 'table', (b) => { b.keepHeaderWithFirstRow = v; })"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">空集合提示</span>
                  <NInput
                    size="small"
                    :input-props="testIdProps('prop-empty-text')"
                    :value="selTable.emptyText"
                    :disabled="readonly"
                    @update:value="(v: string) => editBlock(selTable?.blockId, 'table', (b) => { b.emptyText = v; }, 'empty')"
                  />
                </div>
              </div>

              <div class="prop-section">
                <div class="prop-section__title">明细列</div>
                <div class="col-list">
                  <NButton
                    v-for="c in selTable.columns"
                    :key="c.columnId"
                    size="tiny"
                    :type="selectedColumnId === c.columnId ? 'primary' : 'default'"
                    :secondary="selectedColumnId === c.columnId"
                    :data-testid="`col-item-${c.columnId}`"
                    @click="selectedColumnId = c.columnId"
                  >
                    {{ c.headerText }}
                  </NButton>
                </div>
                <div class="col-actions">
                  <NButton size="tiny" secondary data-testid="col-add" :disabled="readonly" @click="addColumn">+ 新增列</NButton>
                  <NButton size="tiny" quaternary data-testid="col-left" :disabled="!selColumn || readonly" @click="moveColumn(-1)">左移</NButton>
                  <NButton size="tiny" quaternary data-testid="col-right" :disabled="!selColumn || readonly" @click="moveColumn(1)">右移</NButton>
                  <NButton size="tiny" quaternary type="error" data-testid="col-remove" :disabled="!selColumn || readonly" @click="removeColumn">删除</NButton>
                </div>

                <div v-if="selColumn" class="sub-card" data-testid="column-properties" :data-column-id="selColumn.columnId">
                  <div class="sub-card__title">列属性 · {{ selColumn.columnId }}</div>
                  <div class="prop-field">
                    <span class="prop-label">表头文字</span>
                    <NInput
                      size="small"
                      :input-props="testIdProps('prop-col-header')"
                      :value="selColumn.headerText"
                      :disabled="readonly"
                      @update:value="(v: string) => editSelectedColumn((c) => { c.headerText = v; }, 'header')"
                    />
                  </div>
                  <div class="prop-field">
                    <span class="prop-label">绑定字段</span>
                    <NSelect
                      size="small"
                      data-testid="prop-col-field"
                      :data-value="selColumn.fieldKey"
                      :value="selColumn.fieldKey"
                      :options="tableColumnFieldOptions(selTable)"
                      :disabled="readonly"
                      @update:value="(v: string) => editSelectedColumn((c) => { c.fieldKey = v; })"
                    />
                  </div>
                  <div class="prop-grid-2">
                    <div class="prop-field">
                      <span class="prop-label">列宽权重</span>
                      <NInputNumber
                        size="small"
                        :min="0.1"
                        :step="0.1"
                        :show-button="false"
                        :input-props="testIdProps('prop-col-width')"
                        :value="selColumn.widthWeight"
                        :disabled="readonly"
                        @update:value="(v: number | null) => editSelectedColumn((c) => { if (v !== null) c.widthWeight = Math.max(0.1, v); }, 'width')"
                      />
                    </div>
                    <div class="prop-field">
                      <span class="prop-label">小数位</span>
                      <NInputNumber
                        size="small"
                        :min="0"
                        :max="10"
                        :show-button="false"
                        :input-props="testIdProps('prop-col-decimals')"
                        :value="selColumn.format?.decimals ?? null"
                        :disabled="readonly"
                        @update:value="(v: number | null) => editSelectedColumn((c) => { setOptionalFormat(c, { decimals: optNum(v) }); }, 'decimals')"
                      />
                    </div>
                  </div>
                  <div class="prop-field">
                    <span class="prop-label">对齐方式</span>
                    <NButtonGroup size="tiny" data-testid="prop-col-align" :data-value="selColumn.align">
                      <NButton
                        v-for="o in ALIGN_OPTIONS"
                        :key="o.value"
                        :type="selColumn.align === o.value ? 'primary' : 'default'"
                        :secondary="selColumn.align === o.value"
                        :disabled="readonly"
                        @click="editSelectedColumn((c) => { c.align = o.value; })"
                      >
                        {{ o.label }}
                      </NButton>
                    </NButtonGroup>
                  </div>
                  <div class="prop-grid-2">
                    <div class="prop-field">
                      <span class="prop-label">前缀</span>
                      <NInput
                        size="small"
                        :input-props="testIdProps('prop-col-prefix')"
                        :value="selColumn.format?.prefix ?? ''"
                        :disabled="readonly"
                        @update:value="(v: string) => editSelectedColumn((c) => { setOptionalFormat(c, { prefix: v }); }, 'prefix')"
                      />
                    </div>
                    <div class="prop-field">
                      <span class="prop-label">单位</span>
                      <NInput
                        size="small"
                        :input-props="testIdProps('prop-col-unit')"
                        :value="selColumn.format?.unit ?? ''"
                        :disabled="readonly"
                        @update:value="(v: string) => editSelectedColumn((c) => { setOptionalFormat(c, { unit: v }); }, 'unit')"
                      />
                    </div>
                  </div>
                  <div class="prop-switch-row">
                    <span>必填字段</span>
                    <NSwitch
                      size="small"
                      data-testid="prop-col-required"
                      :value="selColumn.required"
                      :disabled="readonly"
                      @update:value="(v: boolean) => editSelectedColumn((c) => { c.required = v; })"
                    />
                  </div>
                  <div class="prop-switch-row">
                    <span>千分位分隔</span>
                    <NSwitch
                      size="small"
                      data-testid="prop-col-grouping"
                      :value="selColumn.format?.useGrouping ?? false"
                      :disabled="readonly"
                      @update:value="(v: boolean) => editSelectedColumn((c) => { setOptionalFormat(c, { useGrouping: v }); })"
                    />
                  </div>
                  <div class="prop-switch-row">
                    <span>长文本跨页续排</span>
                    <NSwitch
                      size="small"
                      data-testid="prop-col-split"
                      :value="selColumn.allowRowSplit"
                      :disabled="readonly"
                      @update:value="(v: boolean) => editSelectedColumn((c) => { c.allowRowSplit = v; })"
                    />
                  </div>
                  <div v-if="selColumn.allowRowSplit" class="prop-field">
                    <span class="prop-label">续页标识模板</span>
                    <NInput
                      size="small"
                      :value="selColumn.continuationPrefixTemplate ?? ''"
                      placeholder="（续 {rowKey}）"
                      :disabled="readonly"
                      @update:value="(v: string) => editSelectedColumn((c) => { if (v) c.continuationPrefixTemplate = v; else delete c.continuationPrefixTemplate; }, 'cont')"
                    />
                  </div>
                </div>
              </div>

              <div class="prop-section">
                <div class="prop-section__title">表尾合计</div>
                <div v-for="(s, index) in selTable.summaryCells" :key="index" class="sub-card" :data-testid="`summary-${index}`">
                  <div class="prop-field">
                    <span class="prop-label">所在列</span>
                    <NSelect
                      size="small"
                      :data-testid="`summary-${index}-col`"
                      :data-value="s.columnId"
                      :value="s.columnId"
                      :options="tableColumnOptions(selTable)"
                      :disabled="readonly"
                      @update:value="(v: string) => editSummary(index, (cell) => { cell.columnId = v; }, 'col')"
                    />
                  </div>
                  <div class="prop-field">
                    <span class="prop-label">标签文字</span>
                    <NInput
                      size="small"
                      :input-props="testIdProps('prop-summary-label')"
                      :value="s.label ?? ''"
                      :disabled="readonly"
                      @update:value="(v: string) => editSummary(index, (cell) => { if (v) cell.label = v; else delete cell.label; }, 'label')"
                    />
                  </div>
                  <div class="prop-field">
                    <span class="prop-label">绑定主表字段</span>
                    <NSelect
                      size="small"
                      data-testid="prop-summary-field"
                      :data-value="s.fieldKey ?? ''"
                      :value="s.fieldKey ?? ''"
                      :options="scalarFieldOptionalOptions"
                      :disabled="readonly"
                      @update:value="(v: string) => editSummary(index, (cell) => { if (v) cell.fieldKey = v; else delete cell.fieldKey; }, 'field')"
                    />
                  </div>
                  <div class="prop-grid-2">
                    <div class="prop-field">
                      <span class="prop-label">前缀</span>
                      <NInput
                        size="small"
                        :input-props="testIdProps('prop-summary-prefix')"
                        :value="s.format?.prefix ?? ''"
                        :disabled="readonly"
                        @update:value="(v: string) => editSummary(index, (cell) => { setOptionalFormat(cell, { prefix: v }); }, 'prefix')"
                      />
                    </div>
                    <div class="prop-field">
                      <span class="prop-label">小数位</span>
                      <NInputNumber
                        size="small"
                        :min="0"
                        :max="10"
                        :show-button="false"
                        :input-props="testIdProps('prop-summary-decimals')"
                        :value="s.format?.decimals ?? null"
                        :disabled="readonly"
                        @update:value="(v: number | null) => editSummary(index, (cell) => { setOptionalFormat(cell, { decimals: optNum(v) }); }, 'decimals')"
                      />
                    </div>
                  </div>
                  <div class="prop-switch-row">
                    <span>千分位</span>
                    <NSwitch
                      size="small"
                      :value="s.format?.useGrouping ?? false"
                      :disabled="readonly"
                      @update:value="(v: boolean) => editSummary(index, (cell) => { setOptionalFormat(cell, { useGrouping: v }); }, 'grouping')"
                    />
                  </div>
                  <NButton size="tiny" quaternary type="error" :disabled="readonly" @click="removeSummary(index)">移除合计</NButton>
                </div>
                <NButton size="small" secondary block data-testid="summary-add" :disabled="readonly" @click="addSummary">
                  + 新增合计单元格
                </NButton>
              </div>
            </template>

            <div v-if="selSignature" class="prop-section">
              <div class="prop-section__title">签字区配置</div>
              <div class="prop-field">
                <span class="prop-label">布局模式</span>
                <NSelect
                  size="small"
                  data-testid="prop-sig-layout-mode"
                  :data-value="selSignature.layoutMode ?? 'grid'"
                  :value="selSignature.layoutMode ?? 'grid'"
                  :options="signatureLayoutModeOptions"
                  :disabled="readonly"
                  @update:value="(v: SignatureLayoutMode) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { b.layoutMode = v; if (v === 'splitColumns') { b.leftColumnWeight ??= 6; b.rightColumnWeight ??= 4; b.leftColumns ??= 1; b.rightColumns ??= 1; } })"
                />
              </div>
              <div v-if="(selSignature.layoutMode ?? 'grid') === 'grid'" class="prop-field">
                <span class="prop-label">列数</span>
                <NInputNumber
                  size="small"
                  :min="1"
                  :max="4"
                  :input-props="testIdProps('prop-sig-columns')"
                  :value="selSignature.columns"
                  :disabled="readonly"
                  @update:value="(v: number | null) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { if (v !== null) b.columns = Math.max(1, Math.trunc(v)); }, 'columns')"
                />
              </div>
              <template v-else>
                <div class="prop-grid-2">
                  <div class="prop-field">
                    <span class="prop-label">左栏宽权重</span>
                    <NInputNumber
                      size="small"
                      :min="1"
                      :step="1"
                      :input-props="testIdProps('prop-sig-left-weight')"
                      :value="selSignature.leftColumnWeight ?? 1"
                      :disabled="readonly"
                      @update:value="(v: number | null) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { if (v !== null) b.leftColumnWeight = Math.max(1, v); }, 'leftWeight')"
                    />
                  </div>
                  <div class="prop-field">
                    <span class="prop-label">右栏宽权重</span>
                    <NInputNumber
                      size="small"
                      :min="1"
                      :step="1"
                      :input-props="testIdProps('prop-sig-right-weight')"
                      :value="selSignature.rightColumnWeight ?? 1"
                      :disabled="readonly"
                      @update:value="(v: number | null) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { if (v !== null) b.rightColumnWeight = Math.max(1, v); }, 'rightWeight')"
                    />
                  </div>
                </div>
                <div class="prop-grid-2">
                  <div class="prop-field">
                    <span class="prop-label">左栏列数</span>
                    <NInputNumber
                      size="small"
                      :min="1"
                      :max="4"
                      :input-props="testIdProps('prop-sig-left-cols')"
                      :value="selSignature.leftColumns ?? 1"
                      :disabled="readonly"
                      @update:value="(v: number | null) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { if (v !== null) b.leftColumns = Math.max(1, Math.trunc(v)); }, 'leftCols')"
                    />
                  </div>
                  <div class="prop-field">
                    <span class="prop-label">右栏列数</span>
                    <NInputNumber
                      size="small"
                      :min="1"
                      :max="4"
                      :input-props="testIdProps('prop-sig-right-cols')"
                      :value="selSignature.rightColumns ?? 1"
                      :disabled="readonly"
                      @update:value="(v: number | null) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { if (v !== null) b.rightColumns = Math.max(1, Math.trunc(v)); }, 'rightCols')"
                    />
                  </div>
                </div>
              </template>
              <div class="prop-field">
                <span class="prop-label">顶部签署声明（可选）</span>
                <NInput
                  size="small"
                  type="textarea"
                  :autosize="{ minRows: 2, maxRows: 4 }"
                  :input-props="testIdProps('prop-sig-header-text')"
                  :value="selSignature.headerTextTemplate ?? ''"
                  placeholder="可选声明，支持 {{字段标识}} 插值"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { if (v) b.headerTextTemplate = v; else delete b.headerTextTemplate; }, 'sigHeader')"
                />
              </div>
              <div class="prop-field">
                <span class="prop-label">分页保持策略</span>
                <NSelect
                  size="small"
                  data-testid="prop-sig-keeptogether"
                  :data-value="selSignature.keepTogether"
                  :value="selSignature.keepTogether"
                  :options="keepTogetherOptions"
                  :disabled="readonly"
                  @update:value="(v: 'auto' | 'required') => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { b.keepTogether = v; })"
                />
              </div>
              <div v-for="slot in selSignature.slots" :key="slot.slotId" class="sub-card" :data-testid="`slot-${slot.slotId}`">
                <div class="prop-field">
                  <span class="prop-label">角色名称</span>
                  <NInput
                    size="small"
                    :input-props="testIdProps(`slot-${slot.slotId}-role`)"
                    :value="slot.roleTitle"
                    :disabled="readonly"
                    @update:value="(v: string) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { const s = b.slots.find((x) => x.slotId === slot.slotId); if (s) s.roleTitle = v; }, `${slot.slotId}:role`)"
                  />
                </div>
                <div v-if="selSignature.layoutMode === 'splitColumns'" class="prop-field">
                  <span class="prop-label">所在区域</span>
                  <NSelect
                    size="small"
                    :data-testid="`slot-${slot.slotId}-placement`"
                    :data-value="slot.placement ?? 'auto'"
                    :value="slot.placement ?? 'auto'"
                    :options="signaturePlacementOptions"
                    :disabled="readonly"
                    @update:value="(v: SignatureSlotPlacement) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { const s = b.slots.find((x) => x.slotId === slot.slotId); if (s) s.placement = v; })"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">绑定方式</span>
                  <NSelect
                    size="small"
                    :data-testid="`slot-${slot.slotId}-mode`"
                    :data-value="slotBindingMode(slot)"
                    :value="slotBindingMode(slot)"
                    :options="signatureBindingModeOptions"
                    :disabled="readonly"
                    @update:value="(v: 'single' | 'collection') => setSignatureSlotMode(slot.slotId, v)"
                  />
                </div>
                <template v-if="slotBindingMode(slot) === 'collection'">
                  <div class="prop-field">
                    <span class="prop-label">记录集合字段</span>
                    <NSelect
                      size="small"
                      :data-testid="`slot-${slot.slotId}-entries-field`"
                      :data-value="slot.entriesFieldKey ?? ''"
                      :value="slot.entriesFieldKey ?? ''"
                      :options="signatureCollectionFieldOptions()"
                      :disabled="readonly"
                      @update:value="(v: string) => updateSlotEntriesField(slot.slotId, v)"
                    />
                  </div>
                  <div class="prop-field">
                    <span class="prop-label">姓名子字段</span>
                    <NSelect
                      size="small"
                      :data-testid="`slot-${slot.slotId}-entry-name`"
                      :data-value="slot.entryNameField ?? 'name'"
                      :value="slot.entryNameField ?? 'name'"
                      :options="signatureEntrySubFieldOptions(slot)"
                      :disabled="readonly"
                      @update:value="(v: string) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { const s = b.slots.find((x) => x.slotId === slot.slotId); if (s) s.entryNameField = v; })"
                    />
                  </div>
                  <div class="prop-field">
                    <span class="prop-label">部门子字段（可选）</span>
                    <NSelect
                      size="small"
                      :data-testid="`slot-${slot.slotId}-entry-dept`"
                      :data-value="slot.entryDepartmentField ?? ''"
                      :value="slot.entryDepartmentField ?? ''"
                      :options="signatureEntrySubFieldOptions(slot, '（不显示部门）')"
                      :disabled="readonly"
                      @update:value="(v: string) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { const s = b.slots.find((x) => x.slotId === slot.slotId); if (s) { if (v) s.entryDepartmentField = v; else delete s.entryDepartmentField; } })"
                    />
                  </div>
                  <div class="prop-field">
                    <span class="prop-label">日期子字段</span>
                    <NSelect
                      size="small"
                      :data-testid="`slot-${slot.slotId}-entry-date`"
                      :data-value="slot.entryDateField ?? 'date'"
                      :value="slot.entryDateField ?? 'date'"
                      :options="signatureEntrySubFieldOptions(slot)"
                      :disabled="readonly"
                      @update:value="(v: string) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { const s = b.slots.find((x) => x.slotId === slot.slotId); if (s) s.entryDateField = v; })"
                    />
                  </div>
                </template>
                <template v-else>
                  <div class="prop-field">
                    <span class="prop-label">姓名字段</span>
                    <NSelect
                      size="small"
                      :value="slot.nameFieldKey ?? ''"
                      :options="scalarFieldOptionalOptions"
                      :disabled="readonly"
                      @update:value="(v: string) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { const s = b.slots.find((x) => x.slotId === slot.slotId); if (s) { if (v) s.nameFieldKey = v; else delete s.nameFieldKey; } })"
                    />
                  </div>
                  <div class="prop-field">
                    <span class="prop-label">日期字段</span>
                    <NSelect
                      size="small"
                      :value="slot.dateFieldKey ?? ''"
                      :options="scalarFieldOptionalOptions"
                      :disabled="readonly"
                      @update:value="(v: string) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { const s = b.slots.find((x) => x.slotId === slot.slotId); if (s) { if (v) s.dateFieldKey = v; else delete s.dateFieldKey; } })"
                    />
                  </div>
                </template>
                <div class="prop-field">
                  <span class="prop-label">留白提示（可选）</span>
                  <NInput
                    size="small"
                    :input-props="testIdProps(`slot-${slot.slotId}-blank-hint`)"
                    :value="slot.blankHint ?? ''"
                    placeholder="无签署记录或留白时显示"
                    :disabled="readonly"
                    @update:value="(v: string) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { const s = b.slots.find((x) => x.slotId === slot.slotId); if (s) { if (v) s.blankHint = v; else delete s.blankHint; } }, `${slot.slotId}:hint`)"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">最小高度 (mm)</span>
                  <NInputNumber
                    size="small"
                    :min="10"
                    :value="slot.minHeightMm"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBlock(selSignature?.blockId, 'signatureGrid', (b) => { const s = b.slots.find((x) => x.slotId === slot.slotId); if (s && v !== null) s.minHeightMm = Math.max(10, v); }, `${slot.slotId}:height`)"
                  />
                </div>
                <NButton size="tiny" quaternary type="error" :disabled="readonly" @click="removeSlot(slot.slotId)">移除此签字格</NButton>
              </div>
              <NButton size="small" secondary block data-testid="slot-add" :disabled="readonly" @click="addSlot">+ 新增签字格</NButton>
            </div>

            <div v-if="selImage" class="prop-section">
              <div class="prop-section__title">图片设置</div>
              <div class="prop-field">
                <span class="prop-label">图片资源编码</span>
                <NInput
                  size="small"
                  :input-props="testIdProps('prop-image-resource-key')"
                  :value="selImage.resourceKey ?? ''"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selImage?.blockId, 'image', (b) => { const trimmed = v.trim(); if (trimmed) { b.resourceKey = trimmed; delete b.resourceKeyField; } else { delete b.resourceKey; } }, 'resKey')"
                />
              </div>
              <div class="prop-field">
                <span class="prop-label">或绑定图片字段</span>
                <NSelect
                  size="small"
                  data-testid="prop-image-resource-field"
                  :data-value="selImage.resourceKeyField ?? ''"
                  :value="selImage.resourceKeyField ?? ''"
                  :options="scopedScalarOptionalOptions"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selImage?.blockId, 'image', (b) => { if (v) { b.resourceKeyField = v; delete b.resourceKey; } else { delete b.resourceKeyField; } })"
                />
              </div>
              <div class="prop-grid-2">
                <div class="prop-field">
                  <span class="prop-label">宽度 (mm)</span>
                  <NInputNumber
                    size="small"
                    :min="5"
                    :step="1"
                    :show-button="false"
                    :input-props="testIdProps('prop-image-width')"
                    :value="selImage.widthMm"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBlock(selImage?.blockId, 'image', (b) => { if (v !== null) b.widthMm = Math.max(5, v); }, 'w')"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">高度 (mm)</span>
                  <NInputNumber
                    size="small"
                    :min="5"
                    :step="1"
                    :show-button="false"
                    :input-props="testIdProps('prop-image-height')"
                    :value="selImage.heightMm"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBlock(selImage?.blockId, 'image', (b) => { if (v !== null) b.heightMm = Math.max(5, v); }, 'h')"
                  />
                </div>
              </div>
              <div class="prop-field">
                <span class="prop-label">对齐方式</span>
                <NButtonGroup size="tiny" data-testid="prop-image-align" :data-value="selImage.align">
                  <NButton
                    v-for="o in ALIGN_OPTIONS"
                    :key="o.value"
                    :type="selImage.align === o.value ? 'primary' : 'default'"
                    :secondary="selImage.align === o.value"
                    :disabled="readonly"
                    @click="editBlock(selImage?.blockId, 'image', (b) => { b.align = o.value; })"
                  >
                    {{ o.label }}
                  </NButton>
                </NButtonGroup>
              </div>
              <div class="prop-field">
                <span class="prop-label">图注文本</span>
                <NInput
                  size="small"
                  :input-props="testIdProps('prop-image-caption')"
                  :value="selImage.captionTemplate ?? ''"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selImage?.blockId, 'image', (b) => { if (v) b.captionTemplate = v; else delete b.captionTemplate; }, 'cap')"
                />
              </div>
              <div class="prop-switch-row">
                <span>必填图片</span>
                <NSwitch
                  size="small"
                  data-testid="prop-image-required"
                  :value="selImage.required"
                  :disabled="readonly"
                  @update:value="(v: boolean) => editBlock(selImage?.blockId, 'image', (b) => { b.required = v; })"
                />
              </div>
            </div>

            <div v-if="selCheck" class="prop-section">
              <div class="prop-section__title">勾选组配置</div>
              <div class="prop-field">
                <span class="prop-label">绑定字段</span>
                <NSelect
                  size="small"
                  data-testid="prop-check-field"
                  :data-value="selCheck.fieldKey"
                  :value="selCheck.fieldKey"
                  :options="scopedScalarOptions"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selCheck?.blockId, 'checkGroup', (b) => { b.fieldKey = v; })"
                />
              </div>
              <div class="prop-grid-2">
                <div class="prop-field">
                  <span class="prop-label">列数</span>
                  <NInputNumber
                    size="small"
                    :min="1"
                    :max="6"
                    :show-button="false"
                    :input-props="testIdProps('prop-check-columns')"
                    :value="selCheck.columns"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBlock(selCheck?.blockId, 'checkGroup', (b) => { if (v !== null) b.columns = Math.max(1, Math.trunc(v)); }, 'cols')"
                  />
                </div>
                <div class="prop-switch-row compact">
                  <span>必填</span>
                  <NSwitch
                    size="small"
                    data-testid="prop-check-required"
                    :value="selCheck.required"
                    :disabled="readonly"
                    @update:value="(v: boolean) => editBlock(selCheck?.blockId, 'checkGroup', (b) => { b.required = v; })"
                  />
                </div>
              </div>
              <div class="prop-section__title" style="margin-top: 6px">候选项</div>
              <div v-for="(opt, idx) in selCheck.options" :key="idx" class="sub-card">
                <div class="prop-field">
                  <span class="prop-label">选项编码</span>
                  <NInput
                    size="small"
                    :value="opt.optionKey"
                    :disabled="readonly"
                    @update:value="(v: string) => editBlock(selCheck?.blockId, 'checkGroup', (b) => { const o = b.options[idx]; if (o) o.optionKey = v; }, `opt${idx}:k`)"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">显示文本</span>
                  <NInput
                    size="small"
                    :value="opt.label"
                    :disabled="readonly"
                    @update:value="(v: string) => editBlock(selCheck?.blockId, 'checkGroup', (b) => { const o = b.options[idx]; if (o) o.label = v; }, `opt${idx}:l`)"
                  />
                </div>
                <NButton size="tiny" quaternary type="error" :disabled="readonly" @click="removeCheckOption(idx)">移除选项</NButton>
              </div>
              <NButton size="small" secondary block data-testid="check-option-add" :disabled="readonly" @click="addCheckOption">
                + 新增候选项
              </NButton>
            </div>

            <div v-if="selGroup" class="prop-section">
              <div class="prop-section__title">分组与嵌套内容</div>
              <div class="prop-field">
                <span class="prop-label">绑定集合</span>
                <NSelect
                  size="small"
                  data-testid="prop-group-dataset"
                  :data-value="selGroup.datasetKey"
                  :value="selGroup.datasetKey"
                  :options="scopedCollectionOptions"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selGroup?.blockId, 'group', (b) => { b.datasetKey = v; })"
                />
              </div>
              <div class="prop-field">
                <span class="prop-label">分组标识字段</span>
                <NSelect
                  size="small"
                  data-testid="prop-group-key"
                  :data-value="selGroup.groupKeyField ?? ''"
                  :value="selGroup.groupKeyField ?? ''"
                  :options="groupKeyFieldOptions(selGroup)"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selGroup?.blockId, 'group', (b) => { if (v) b.groupKeyField = v; else delete b.groupKeyField; })"
                />
              </div>
              <div class="prop-field">
                <span class="prop-label">分组标题模板</span>
                <NInput
                  size="small"
                  :input-props="testIdProps('prop-group-header')"
                  :value="selGroup.headerTemplate ?? ''"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selGroup?.blockId, 'group', (b) => { if (v) b.headerTemplate = v; else delete b.headerTemplate; }, 'gh')"
                />
              </div>
              <div class="prop-field">
                <span class="prop-label">分组小计模板</span>
                <NInput
                  size="small"
                  :input-props="testIdProps('prop-group-footer')"
                  :value="selGroup.footerTemplate ?? ''"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selGroup?.blockId, 'group', (b) => { if (v) b.footerTemplate = v; else delete b.footerTemplate; }, 'gf')"
                />
              </div>
              <div class="prop-switch-row">
                <span>分组标题不孤立分页</span>
                <NSwitch
                  size="small"
                  data-testid="prop-group-keep-header"
                  :value="selGroup.keepHeaderWithFirstChild"
                  :disabled="readonly"
                  @update:value="(v: boolean) => editBlock(selGroup?.blockId, 'group', (b) => { b.keepHeaderWithFirstChild = v; })"
                />
              </div>
              <div class="prop-switch-row">
                <span>跨页重复分组标题</span>
                <NSwitch
                  size="small"
                  data-testid="prop-group-repeat-header"
                  :value="selGroup.repeatHeaderOnPages"
                  :disabled="readonly"
                  @update:value="(v: boolean) => editBlock(selGroup?.blockId, 'group', (b) => { b.repeatHeaderOnPages = v; })"
                />
              </div>
              <div class="prop-field">
                <span class="prop-label">空分组提示</span>
                <NInput
                  size="small"
                  :input-props="testIdProps('prop-group-empty')"
                  :value="selGroup.emptyText"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selGroup?.blockId, 'group', (b) => { b.emptyText = v; }, 'ge')"
                />
              </div>
              <div class="prop-section__title" style="margin-top: 6px">添加嵌套子区块</div>
              <div class="quick-add">
                <NButton size="tiny" secondary :disabled="readonly" @click="addChildToSelectedGroup(createParagraphBlock())">+ 子段落</NButton>
                <NButton size="tiny" secondary :disabled="readonly" @click="addChildToSelectedGroup(createFieldGridBlock())">+ 子字段网格</NButton>
                <NButton size="tiny" secondary :disabled="readonly" @click="addChildToSelectedGroup(createImageBlock())">+ 子图片</NButton>
                <NButton
                  size="tiny"
                  secondary
                  :disabled="readonly"
                  @click="addChildToSelectedGroup(createBarcodeBlock(groupChildrenFields(selGroup).find((x) => x.dataType === 'string')?.fieldKey ?? ''))"
                >
                  + 子条码
                </NButton>
                <NButton
                  size="tiny"
                  secondary
                  :disabled="readonly"
                  @click="addChildToSelectedGroup(createQrCodeBlock(groupChildrenFields(selGroup).find((x) => x.dataType === 'string')?.fieldKey ?? ''))"
                >
                  + 子二维码
                </NButton>
                <NButton
                  size="tiny"
                  secondary
                  :disabled="readonly"
                  @click="addChildToSelectedGroup(createCheckGroupBlock(groupChildrenFields(selGroup).find((x) => x.dataType !== 'collection')?.fieldKey ?? ''))"
                >
                  + 子勾选组
                </NButton>
                <NButton
                  v-for="subCol in groupChildrenFields(selGroup).filter((x) => x.dataType === 'collection')"
                  :key="subCol.fieldKey"
                  size="tiny"
                  secondary
                  type="primary"
                  :disabled="readonly"
                  @click="addChildToSelectedGroup(createTableFromCollection(subCol))"
                >
                  + 子表（{{ subCol.label }}）
                </NButton>
              </div>
            </div>

            <div v-if="selBarcode" class="prop-section" data-testid="prop-section-barcode">
              <div class="prop-section__title">条码与二维码设置</div>
              <div class="prop-field">
                <span class="prop-label">编码制式</span>
                <NSelect
                  size="small"
                  data-testid="prop-barcode-symbology"
                  :data-value="selBarcode.symbology"
                  :value="selBarcode.symbology"
                  :options="barcodeSymbologyOptions"
                  :disabled="readonly"
                  @update:value="(v: BarcodeSymbology) => editBlock(selBarcode?.blockId, 'barcode', (b) => { b.symbology = v; if (v === 'qrCode' && !b.qrEccLevel) b.qrEccLevel = 'm'; })"
                />
              </div>
              <div class="prop-field">
                <span class="prop-label">绑定字符串字段</span>
                <NSelect
                  size="small"
                  data-testid="prop-barcode-field"
                  :data-value="selBarcode.fieldKey ?? ''"
                  :value="selBarcode.fieldKey ?? ''"
                  :options="scopedBarcodeFieldOptionalOptions"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selBarcode?.blockId, 'barcode', (b) => { if (v) { b.fieldKey = v; delete b.valueTemplate; } else { delete b.fieldKey; } })"
                />
              </div>
              <div class="prop-field">
                <span class="prop-label">或内容模板（支持双花括号字段插值）</span>
                <NInput
                  size="small"
                  :input-props="testIdProps('prop-barcode-template')"
                  :value="selBarcode.valueTemplate ?? ''"
                  placeholder="例如：DOC-{{documentNo}}"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selBarcode?.blockId, 'barcode', (b) => { if (v) { b.valueTemplate = v; delete b.fieldKey; } else { delete b.valueTemplate; } }, 'bcTpl')"
                />
              </div>
              <div class="prop-grid-2">
                <div class="prop-field">
                  <span class="prop-label">宽度 (mm)</span>
                  <NInputNumber
                    size="small"
                    :min="4"
                    :step="1"
                    :show-button="false"
                    :input-props="testIdProps('prop-barcode-width')"
                    :value="selBarcode.widthMm"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBlock(selBarcode?.blockId, 'barcode', (b) => { if (v !== null && Number.isFinite(v)) b.widthMm = Math.max(4, Number(v.toFixed(1))); }, 'bcW')"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">高度 (mm)</span>
                  <NInputNumber
                    size="small"
                    :min="4"
                    :step="1"
                    :show-button="false"
                    :input-props="testIdProps('prop-barcode-height')"
                    :value="selBarcode.heightMm"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBlock(selBarcode?.blockId, 'barcode', (b) => { if (v !== null && Number.isFinite(v)) b.heightMm = Math.max(4, Number(v.toFixed(1))); }, 'bcH')"
                  />
                </div>
              </div>
              <div v-if="selBarcode.symbology === 'qrCode'" class="prop-field">
                <span class="prop-label">QR 容错级别</span>
                <NSelect
                  size="small"
                  data-testid="prop-barcode-ecc"
                  :data-value="selBarcode.qrEccLevel ?? 'm'"
                  :value="selBarcode.qrEccLevel ?? 'm'"
                  :options="qrEccOptions"
                  :disabled="readonly"
                  @update:value="(v: QrErrorCorrectionLevel) => editBlock(selBarcode?.blockId, 'barcode', (b) => { b.qrEccLevel = v; })"
                />
              </div>
              <div class="prop-grid-2">
                <div class="prop-field">
                  <span class="prop-label">静区模块数（可选）</span>
                  <NInputNumber
                    size="small"
                    :min="selBarcode.symbology === 'qrCode' ? 1 : 4"
                    :max="selBarcode.symbology === 'qrCode' ? 20 : 40"
                    :step="1"
                    :show-button="false"
                    clearable
                    :placeholder="selBarcode.symbology === 'qrCode' ? '默认 4' : '默认 10'"
                    :input-props="testIdProps('prop-barcode-quiet-zone')"
                    :value="selBarcode.quietZoneModules ?? null"
                    :disabled="readonly"
                    @update:value="(v: number | null) => editBlock(selBarcode?.blockId, 'barcode', (b) => { if (v !== null && Number.isFinite(v)) b.quietZoneModules = Math.trunc(v); else delete b.quietZoneModules; }, 'bcQz')"
                  />
                </div>
                <div class="prop-field">
                  <span class="prop-label">编码文本字号 (pt)</span>
                  <NInputNumber
                    size="small"
                    :min="5"
                    :max="24"
                    :step="0.5"
                    :show-button="false"
                    :input-props="testIdProps('prop-barcode-value-fontsize')"
                    :value="selBarcode.valueFontSizePt ?? 8.5"
                    :disabled="readonly || !selBarcode.showValueText"
                    @update:value="(v: number | null) => editBlock(selBarcode?.blockId, 'barcode', (b) => { if (v !== null && Number.isFinite(v)) b.valueFontSizePt = Math.max(5, Math.min(24, Number(v.toFixed(1)))); }, 'bcFs')"
                  />
                </div>
              </div>
              <div class="prop-field">
                <span class="prop-label">对齐方式</span>
                <NButtonGroup size="tiny" data-testid="prop-barcode-align" :data-value="selBarcode.align">
                  <NButton
                    v-for="o in ALIGN_OPTIONS"
                    :key="o.value"
                    :type="selBarcode.align === o.value ? 'primary' : 'default'"
                    :secondary="selBarcode.align === o.value"
                    :disabled="readonly"
                    @click="editBlock(selBarcode?.blockId, 'barcode', (b) => { b.align = o.value; })"
                  >
                    {{ o.label }}
                  </NButton>
                </NButtonGroup>
              </div>
              <div class="prop-field">
                <span class="prop-label">图注文本（可选）</span>
                <NInput
                  size="small"
                  :input-props="testIdProps('prop-barcode-caption')"
                  :value="selBarcode.captionTemplate ?? ''"
                  :disabled="readonly"
                  @update:value="(v: string) => editBlock(selBarcode?.blockId, 'barcode', (b) => { if (v) b.captionTemplate = v; else delete b.captionTemplate; }, 'bcCap')"
                />
              </div>
              <div class="prop-switch-row">
                <span>显示编码原文</span>
                <NSwitch
                  size="small"
                  data-testid="prop-barcode-show-text"
                  :value="selBarcode.showValueText"
                  :disabled="readonly"
                  @update:value="(v: boolean) => editBlock(selBarcode?.blockId, 'barcode', (b) => { b.showValueText = v; })"
                />
              </div>
              <div class="prop-switch-row">
                <span>必填条码</span>
                <NSwitch
                  size="small"
                  data-testid="prop-barcode-required"
                  :value="selBarcode.required"
                  :disabled="readonly"
                  @update:value="(v: boolean) => editBlock(selBarcode?.blockId, 'barcode', (b) => { b.required = v; })"
                />
              </div>
            </div>
          </template>
        </div>
      </aside>

      <!-- 预览区（分屏或全屏预览模式） -->
      <div v-if="viewMode !== 'design'" class="tenon-designer__preview-pane" data-testid="designer-preview-pane">
        <slot name="preview-pane" />
      </div>
    </div>
  </section>
</template>

<style scoped>
.tenon-designer {
  --tenon-border: var(--tenon-designer-border, #e2e8f0);
  --tenon-accent: var(--tenon-designer-accent, #2563eb);
  --tenon-danger: #dc2626;
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  background: #f3f5f8;
  color: #0f172a;
  font-size: 13px;
}
.tenon-designer__toolbar {
  display: flex;
  flex-wrap: nowrap;
  gap: 10px;
  align-items: center;
  justify-content: space-between;
  height: 48px;
  padding: 0 14px;
  border-bottom: 1px solid var(--tenon-border);
  background: #fff;
  flex-shrink: 0;
  overflow-x: auto;
}
.tenon-designer__tb-left,
.tenon-designer__tb-center,
.tenon-designer__tb-right {
  display: flex;
  gap: 8px;
  align-items: center;
  flex-shrink: 0;
}
.tenon-designer__name {
  font-size: 13px;
  font-weight: 600;
  color: #0f172a;
  max-width: 180px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.tenon-designer__sample-select {
  width: 168px;
}
.tenon-designer__body {
  display: grid;
  flex: 1;
  min-height: 0;
  overflow: hidden;
}
.tenon-designer__body.mode-design {
  grid-template-columns: 264px minmax(360px, 1fr) 300px;
}
.tenon-designer__body.mode-split {
  grid-template-columns: 224px minmax(300px, 1fr) 268px minmax(380px, 42%);
}
.tenon-designer__body.mode-preview {
  grid-template-columns: 1fr;
}
.tenon-designer__left,
.tenon-designer__right {
  display: flex;
  flex-direction: column;
  min-height: 0;
  background: #fff;
}
.tenon-designer__left {
  border-right: 1px solid var(--tenon-border);
}
.tenon-designer__right {
  border-left: 1px solid var(--tenon-border);
}
.tenon-designer__preview-pane {
  min-height: 0;
  height: 100%;
  border-left: 1px solid var(--tenon-border);
  background: #fff;
  overflow: hidden;
}
.tenon-designer__body.mode-preview .tenon-designer__preview-pane {
  border-left: 0;
}
.tenon-designer__tabs {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 4px;
  padding: 8px;
  border-bottom: 1px solid var(--tenon-border);
  background: #f8fafc;
  flex-shrink: 0;
}
.seg-tab {
  display: inline-flex;
  gap: 5px;
  align-items: center;
  justify-content: center;
  padding: 6px 8px;
  border: 1px solid transparent;
  border-radius: 6px;
  background: transparent;
  color: #475569;
  font-size: 12px;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.15s ease;
}
.seg-tab:hover {
  color: #0f172a;
  background: #eef2f6;
}
.seg-tab.active {
  border-color: #cbd5e1;
  background: #fff;
  color: var(--tenon-accent);
  font-weight: 600;
  box-shadow: 0 1px 2px rgb(15 23 42 / 5%);
}
.tenon-designer__panel-scroll {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 10px;
}
.field-search {
  margin-bottom: 6px;
}
.hint {
  margin: 0 0 10px;
  color: #64748b;
  font-size: 11px;
}
.panel-group-title {
  margin: 10px 0 6px;
  color: #64748b;
  font-size: 11px;
  font-weight: 600;
  letter-spacing: 0.03em;
  text-transform: uppercase;
}
.panel-group-title:first-child {
  margin-top: 2px;
}
.tenon-designer__list {
  display: grid;
  gap: 8px;
}
.field-row {
  display: grid;
  gap: 5px;
  padding: 8px 10px;
  border: 1px solid var(--tenon-border);
  border-radius: 7px;
  background: #fff;
  cursor: grab;
  transition: border-color 0.15s ease, box-shadow 0.15s ease;
}
.field-row:hover {
  border-color: #93c5fd;
  box-shadow: 0 1px 4px rgb(37 99 235 / 8%);
}
.field-row__head {
  display: flex;
  gap: 6px;
  align-items: center;
  justify-content: space-between;
}
.field-row__label {
  font-size: 12px;
  font-weight: 600;
  color: #0f172a;
}
.field-row__meta {
  display: block;
  color: #64748b;
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11px;
}
.field-row__sample {
  display: block;
  color: #94a3b8;
  font-size: 11px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.field-row .children {
  margin: 2px 0;
  padding-left: 16px;
  color: #475569;
  font-size: 11px;
}
.quick-add {
  display: grid;
  grid-template-columns: repeat(2, 1fr);
  gap: 6px;
}
.tree-list {
  display: grid;
  gap: 2px;
}
.tree-item {
  display: flex;
  gap: 6px;
  align-items: center;
  width: 100%;
  padding: 6px 8px;
  border: 1px solid transparent;
  border-radius: 6px;
  background: transparent;
  color: #334155;
  font-size: 12px;
  text-align: left;
  cursor: pointer;
  transition: background-color 0.12s ease;
}
.tree-item:hover {
  background: #f1f5f9;
}
.tree-item.child {
  padding-left: 22px;
  color: #64748b;
}
.tree-item.active {
  border-color: #bfdbfe;
  background: #eff6ff;
  color: var(--tenon-accent);
  font-weight: 600;
}
.tree-item.error {
  color: var(--tenon-danger);
}
.tree-kind {
  padding: 0 5px;
  border-radius: 4px;
  background: #f1f5f9;
  color: #475569;
  font-size: 10px;
  flex-shrink: 0;
}
.tree-item.active .tree-kind {
  background: #dbeafe;
  color: #1d4ed8;
}
.tree-label {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.tree-actions {
  display: flex;
  gap: 4px;
  padding: 2px 6px 4px;
}
.tenon-designer__canvas-wrap {
  display: flex;
  flex-direction: column;
  align-items: center;
  min-height: 0;
  overflow: auto;
  padding: 14px 20px 32px;
  background: #f1f4f9;
  background-image: radial-gradient(#d8e0ea 1px, transparent 1px);
  background-size: 18px 18px;
}
.canvas-meta-bar {
  display: flex;
  gap: 16px;
  align-items: center;
  justify-content: center;
  margin-bottom: 10px;
  padding: 3px 12px;
  border-radius: 999px;
  background: rgb(255 255 255 / 85%);
  border: 1px solid var(--tenon-border);
  color: #64748b;
  font-size: 11px;
}
.paper {
  display: grid;
  gap: 10px;
  align-content: start;
  width: 100%;
  max-width: 620px;
  min-height: 760px;
  padding: 28px 32px;
  border-radius: 3px;
  background: #fff;
  box-shadow: 0 1px 3px rgb(15 23 42 / 7%), 0 10px 28px rgb(15 23 42 / 9%);
}
.paper.is-landscape {
  max-width: 820px;
  min-height: 560px;
}
.band {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr) minmax(0, 1fr);
  gap: 8px;
  align-items: start;
  padding: 4px 2px;
  border-radius: 4px;
  color: #64748b;
  font-size: 11px;
}
.band-cell {
  min-height: 16px;
  padding: 1px 3px;
  border-radius: 3px;
  white-space: pre-wrap;
  word-break: break-word;
  cursor: pointer;
}
.band-cell:hover {
  background: #f1f5f9;
  color: #1e293b;
}
.band-cell--left {
  text-align: left;
}
.band-cell--center {
  text-align: center;
}
.band-cell--right {
  text-align: right;
}
.prop-section__head-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}
.band-active-hint {
  color: #64748b;
  font-size: 11px;
}
.band-insert-bar {
  display: flex;
  flex-direction: column;
  gap: 6px;
}
.band-insert-vars {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}
.band-region-field {
  padding: 4px;
  margin: -4px;
  border-radius: 5px;
}
.band-region-field.is-focused-region {
  background: #f8fafc;
}
.band-header {
  border-bottom: 1px dashed #e2e8f0;
}
.band-footer {
  margin-top: 8px;
  border-top: 1px dashed #e2e8f0;
}
.canvas-empty {
  padding: 96px 20px;
}
.empty {
  color: #94a3b8;
}
.block {
  position: relative;
  padding: 8px 10px;
  border: 1px dashed transparent;
  border-radius: 6px;
  cursor: pointer;
  transition: border-color 0.12s ease, background-color 0.12s ease;
}
.block:hover {
  border-color: #cbd5e1;
  background: #fafcff;
}
.block.selected {
  border-style: solid;
  border-color: var(--tenon-accent);
  background: #eff6ff;
}
.block-floating-bar {
  position: absolute;
  top: -11px;
  right: 8px;
  z-index: 2;
  display: none;
  gap: 2px;
  align-items: center;
  padding: 2px 4px;
  border: 1px solid #bfdbfe;
  border-radius: 5px;
  background: #fff;
  box-shadow: 0 2px 6px rgb(15 23 42 / 10%);
}
.block:hover > .block-floating-bar,
.block.selected > .block-floating-bar {
  display: inline-flex;
}
.block-floating-tag {
  padding: 0 5px;
  color: #1d4ed8;
  font-size: 10px;
  font-weight: 600;
}
.mini-icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 20px;
  height: 20px;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: #475569;
  cursor: pointer;
}
.mini-icon-btn:hover:not(:disabled) {
  background: #f1f5f9;
  color: #0f172a;
}
.mini-icon-btn.danger:hover:not(:disabled) {
  background: #fee2e2;
  color: #dc2626;
}
.mini-icon-btn:disabled {
  opacity: 0.35;
  cursor: not-allowed;
}
.block.has-error,
.has-error {
  outline: 2px solid var(--tenon-danger);
  outline-offset: -1px;
}
.block h3,
.block p {
  margin: 0;
}
.grid {
  display: grid;
  gap: 6px 14px;
}
.grid em {
  color: #64748b;
  font-style: normal;
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11px;
}
.slot {
  padding: 18px 8px 6px;
  border: 1px solid #cbd5e1;
  border-radius: 4px;
  color: #334155;
  background: #fcfdff;
  font-size: 12px;
}
.sig-header-note {
  margin-bottom: 6px;
  padding: 6px 8px;
  border: 1px solid #cbd5e1;
  border-radius: 4px;
  background: #f8fafc;
  color: #334155;
  font-size: 12px;
}
.sig-split {
  display: flex;
  flex-direction: column;
  gap: 6px;
}
.sig-top-row {
  display: grid;
  gap: 6px;
}
.sig-columns {
  display: grid;
  gap: 6px;
}
.sig-col-group {
  display: grid;
  gap: 6px;
  align-content: start;
}
.table {
  border-radius: 4px;
  overflow: hidden;
  border: 1px solid #cbd5e1;
}
.table .row {
  display: flex;
}
.table .cell {
  min-width: 0;
  padding: 5px 6px;
  overflow: hidden;
  border-right: 1px solid #e2e8f0;
  border-bottom: 1px solid #e2e8f0;
  background: #fff;
  font: inherit;
  font-size: 12px;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.table .cell:last-child {
  border-right: 0;
}
.table .row:last-child .cell {
  border-bottom: 0;
}
.table .row.head .cell {
  background: #f1f5f9;
  color: #1e293b;
  font-weight: 600;
  cursor: pointer;
  border-top: 0;
  border-left: 0;
}
.table .row.head .cell.selected {
  background: #dbeafe;
  color: #1d4ed8;
  outline: 2px solid var(--tenon-accent);
  outline-offset: -2px;
}
.table .row.sample .cell {
  color: #64748b;
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11px;
}
.table .row.foot .cell {
  background: #f8fafc;
  font-weight: 600;
}
.image-placeholder {
  display: grid;
  gap: 4px;
}
.image-box {
  display: inline-block;
  padding: 12px 16px;
  border: 1px dashed #94a3b8;
  border-radius: 6px;
  background: #f8fafc;
  color: #475569;
  font-size: 12px;
}
.barcode-box {
  display: inline-flex;
  gap: 6px;
  align-items: center;
  padding: 10px 14px;
  border: 1px dashed #64748b;
  border-radius: 6px;
  background: repeating-linear-gradient(90deg, #f8fafc 0, #f8fafc 6px, #f1f5f9 6px, #f1f5f9 8px);
  color: #1e293b;
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11.5px;
}
.check-preview {
  display: grid;
  gap: 6px;
}
.group-box {
  display: grid;
  gap: 8px;
  padding: 8px;
  border: 1px solid #bfdbfe;
  border-left: 3px solid #2563eb;
  border-radius: 6px;
  background: #f8fbff;
}
.group-head {
  padding: 5px 8px;
  border-radius: 4px;
  background: #eff6ff;
  color: #1e3a8a;
  font-weight: 600;
  font-size: 12px;
}
.group-foot {
  padding: 4px 8px;
  border-radius: 4px;
  background: #f1f5f9;
  color: #475569;
  font-size: 12px;
}
.child-block {
  background: #fff;
}
.prop-header {
  display: flex;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
  padding: 10px 12px;
  border-bottom: 1px solid var(--tenon-border);
  background: #f8fafc;
  flex-shrink: 0;
}
.prop-header__title {
  font-size: 13px;
  font-weight: 600;
  color: #0f172a;
}
.prop-body {
  display: flex;
  flex-direction: column;
  gap: 12px;
}
.prop-section {
  display: grid;
  gap: 8px;
  padding: 10px;
  border: 1px solid var(--tenon-border);
  border-radius: 8px;
  background: #fcfdff;
}
.prop-section__title {
  font-size: 11px;
  font-weight: 600;
  color: #64748b;
  letter-spacing: 0.03em;
  text-transform: uppercase;
}
.prop-field {
  display: grid;
  gap: 4px;
}
.prop-label {
  font-size: 12px;
  color: #475569;
}
.prop-grid-2 {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}
.prop-switch-row {
  display: flex;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
  padding: 2px 0;
  font-size: 12px;
  color: #334155;
}
.prop-switch-row.compact {
  align-self: end;
  padding-bottom: 4px;
}
.sub-card {
  display: grid;
  gap: 8px;
  padding: 10px;
  border: 1px solid #e2e8f0;
  border-radius: 7px;
  background: #fff;
}
.band-region-field.has-warning {
  padding: 6px;
  border: 1px solid #f59e0b;
  border-radius: 6px;
  background: #fffbeb;
}
.band.has-warning,
.block.has-warning {
  border-color: #f59e0b;
  background: #fffbeb;
}
.sub-card__title {
  font-size: 11px;
  font-weight: 600;
  color: #2563eb;
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
}
.col-list,
.col-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 5px;
}
</style>

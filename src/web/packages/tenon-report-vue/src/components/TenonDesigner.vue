<script setup lang="ts">
import { computed, nextTick, ref } from 'vue';
import {
  NButton,
  NInput,
  NInputNumber,
  NSelect,
  NSwitch,
  NTag,
} from 'naive-ui';
import { useScopedCatalog } from '../composables/useScopedCatalog';
import { useTemplateHistory } from '../composables/useTemplateHistory';
import AlignButtonGroup from './designer/AlignButtonGroup.vue';
import BandInspector from './designer/BandInspector.vue';
import DesignerCanvas from './designer/DesignerCanvas.vue';
import DesignerLeftPanel from './designer/DesignerLeftPanel.vue';
import DesignerToolbar from './designer/DesignerToolbar.vue';
import {
  BAND_SIDE_SHORT,
  BLOCK_KIND_LABEL,
  FIELD_DRAG_TYPE,
  MARGIN_FIELDS,
  type BandName,
  type BandSideKey,
} from './designer/designerConstants';
import {
  PAGE_SIZE_PRESETS,
  addScalarFieldToTemplate,
  applyPageSizePreset,
  createBarcodeBlock,
  createCheckGroupBlock,
  createColumnFromField,
  createFieldGridBlock,
  createImageBlock,
  createParagraphBlock,
  createQrCodeBlock,
  createRowNumberColumn,
  createTableFromCollection,
  detectPageSizePresetKey,
  findBlock,
  findBlockLocation,
  moveItem,
  newId,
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
  TitleBlock,
} from '../types';
import { testIdProps } from '../utils';

const props = withDefaults(
  defineProps<{
    /** 当前编辑中的报表模板对象（双向绑定）。 */
    template: ReportTemplate;
    /** 宿主提供的字段目录，用于字段拖拽与绑定下拉选项。 */
    catalog: DataCatalog;
    /** 最近一次预览或静态校验返回的诊断条目。 */
    diagnostics?: RenderDiagnostic[];
    /** 设计器预览时可选的虚构样例清单。 */
    samples?: Array<{ key: string; label: string }>;
    /** 当前选中的样例键（双向绑定）。 */
    selectedSampleKey?: string;
    /** 当前草稿修订号，仅用于工具栏状态展示。 */
    revision?: number;
    /** 是否处于保存/发布/打开中，用于禁用操作按钮。 */
    saving?: boolean;
    /** 是否正在生成预览。 */
    previewing?: boolean;
    /** 是否只读展示（禁用编辑与保存）。 */
    readonly?: boolean;
    /** 布局模式：纯设计、左右分屏或纯预览。 */
    viewMode?: 'design' | 'split' | 'preview';
    /** 宿主自行提供创建/复制入口时隐藏组件内置的新建与复制按钮。 */
    hideCreateActions?: boolean;
    /** 宿主当前的预览绑定校验策略，仅用于状态徽章展示。 */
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
  /** 模板发生编辑、撤销或重做时发出最新快照。 */
  (e: 'update:template', value: ReportTemplate): void;
  /** 切换预览样例时发出。 */
  (e: 'update:selectedSampleKey', value: string): void;
  /** 请求宿主保存草稿时发出。 */
  (e: 'save'): void;
  /** 请求宿主发布模板版本时发出。 */
  (e: 'publish'): void;
  /** 请求宿主渲染当前预览时发出。 */
  (e: 'preview'): void;
  /** 点击内置新建空白模板按钮时发出。 */
  (e: 'create-blank'): void;
  /** 点击内置复制当前模板按钮时发出。 */
  (e: 'duplicate'): void;
}>();

defineSlots<{
  /** 工具栏左侧插槽（如宿主的模板选择器与新建弹窗）。 */
  'toolbar-left'?: () => unknown;
  /** 工具栏中间插槽（如设计/分屏/预览切换器）。 */
  'toolbar-center'?: () => unknown;
  /** 分屏与预览模式下右侧的 PDF 预览容器插槽。 */
  'preview-pane'?: () => unknown;
}>();

const leftTab = ref<'fields' | 'structure'>('fields');
const fieldSearch = ref('');
const selectedBlockId = ref<string | null>(null);
const selectedColumnId = ref<string | null>(null);
const rootEl = ref<HTMLElement | null>(null);
const slotBindingModeDraft = ref<Record<string, 'single' | 'collection'>>({});
const activeHeaderSide = ref<BandSideKey>('leftText');
const activeFooterSide = ref<BandSideKey>('leftText');
const focusedBandTarget = ref<string | null>(null);
const bandSelectionMap = ref<Record<string, { start: number; end: number }>>({});
const headerInsertField = ref<string | null>(null);
const footerInsertField = ref<string | null>(null);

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

const { history, canUndo, canRedo, apply, commit, editBlock, undo, redo } = useTemplateHistory({
  getTemplate: () => props.template,
  isReadonly: () => props.readonly,
  onEmit: (next) => emit('update:template', next),
  onAfterChange: ensureSelectionValid,
  onExternalReset: () => {
    slotBindingModeDraft.value = {};
    bandSelectionMap.value = {};
    focusedBandTarget.value = null;
  },
});

const {
  selectedBlock,
  scalarFields,
  collectionFields,
  filteredScalarFields,
  filteredCollectionFields,
  scopedScalarFields,
  scopedCollectionFields,
  datasetChildren,
  groupChildrenFields,
  flatTreeBlocks,
  errorBlockIds,
  warningBlockIds,
  errorColumnKeys,
  warningColumnKeys,
  errorCount,
  warningCount,
} = useScopedCatalog({
  getTemplate: () => props.template,
  getCatalog: () => props.catalog,
  getDiagnostics: () => props.diagnostics,
  selectedBlockId,
  fieldSearch,
});

// ───────────── 选择与派生数据 ─────────────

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

  const block = findBlock(props.template, diagnostic.blockId ?? null);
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
    : { ...createRowNumberColumn(), columnId: '', headerText: '新列', widthWeight: 1, align: 'left' };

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

// ───────────── 勾选组与页面预设 ─────────────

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

function onPagePresetChange(presetKey: string): void {
  if (presetKey === 'custom') {
    return;
  }
  commit((draft) => {
    draft.page = applyPageSizePreset(draft.page, presetKey);
  });
}
</script>

<template>
  <section ref="rootEl" class="tenon-designer" data-testid="tenon-designer">
    <DesignerToolbar
      :template-name="template.name"
      :revision="revision"
      :binding-mode="bindingMode"
      :error-count="errorCount"
      :warning-count="warningCount"
      :hide-create-actions="hideCreateActions"
      :can-undo="canUndo"
      :can-redo="canRedo"
      :readonly="readonly"
      :selected-sample-key="selectedSampleKey"
      :sample-options="sampleOptions"
      :previewing="previewing"
      :saving="saving"
      @create-blank="emit('create-blank')"
      @duplicate="emit('duplicate')"
      @undo="undo"
      @redo="redo"
      @update:selected-sample-key="emit('update:selectedSampleKey', $event)"
      @preview="emit('preview')"
      @save="emit('save')"
      @publish="emit('publish')"
    >
      <template #toolbar-left><slot name="toolbar-left" /></template>
      <template #toolbar-center><slot name="toolbar-center" /></template>
    </DesignerToolbar>

    <div class="tenon-designer__body" :class="`mode-${viewMode}`">
      <DesignerLeftPanel
        v-show="viewMode !== 'preview'"
        v-model:left-tab="leftTab"
        v-model:field-search="fieldSearch"
        :filtered-scalar-fields="filteredScalarFields"
        :filtered-collection-fields="filteredCollectionFields"
        :scalar-fields="scalarFields"
        :first-string-field-key="firstStringFieldKey"
        :flat-tree-blocks="flatTreeBlocks"
        :selected-block-id="selectedBlockId"
        :selected-column-id="selectedColumnId"
        :error-block-ids="errorBlockIds"
        :error-column-keys="errorColumnKeys"
        :readonly="readonly"
        @add-field="addFieldToDocument"
        @add-block="addBlock"
        @select-page="selectPage"
        @select-block="selectBlock"
        @move-block="moveBlock"
        @remove-block="removeBlock"
      />

      <DesignerCanvas
        v-show="viewMode !== 'preview'"
        :template="template"
        :page-size-badge-label="pageSizeBadgeLabel"
        :effective-page-width-mm="effectivePageWidthMm"
        :effective-page-height-mm="effectivePageHeightMm"
        :paper-custom-style="paperCustomStyle"
        :selected-block-id="selectedBlockId"
        :selected-column-id="selectedColumnId"
        :error-block-ids="errorBlockIds"
        :warning-block-ids="warningBlockIds"
        :error-column-keys="errorColumnKeys"
        :readonly="readonly"
        @canvas-drop="onCanvasDrop"
        @select-page="selectPage"
        @focus-band="focusBandEditor"
        @select-block="selectBlock"
        @move-block="moveBlock"
        @remove-block="removeBlock"
      />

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

            <BandInspector
              band="header"
              title="页眉设置"
              :data="template.header"
              :active-side="activeHeaderSide"
              :focused-target="focusedBandTarget"
              :insert-field="headerInsertField"
              :field-options="rootScalarFieldOptions"
              :error-block-ids="errorBlockIds"
              :error-column-keys="errorColumnKeys"
              :warning-column-keys="warningColumnKeys"
              :readonly="readonly"
              @edit-text="(side, v) => editBand('header', side, v)"
              @edit-number="(prop, v) => editBandNumber('header', prop, v)"
              @capture-cursor="(side, ev) => captureBandCursor('header', side, ev)"
              @insert-field="(k) => onInsertBandField('header', k)"
              @insert-snippet="(s) => insertIntoBand('header', s)"
              @fill-page-number="fillPageNumber('header')"
            />

            <BandInspector
              band="footer"
              title="页脚设置"
              :data="template.footer"
              :active-side="activeFooterSide"
              :focused-target="focusedBandTarget"
              :insert-field="footerInsertField"
              :field-options="rootScalarFieldOptions"
              :error-block-ids="errorBlockIds"
              :error-column-keys="errorColumnKeys"
              :warning-column-keys="warningColumnKeys"
              :readonly="readonly"
              @edit-text="(side, v) => editBand('footer', side, v)"
              @edit-number="(prop, v) => editBandNumber('footer', prop, v)"
              @capture-cursor="(side, ev) => captureBandCursor('footer', side, ev)"
              @insert-field="(k) => onInsertBandField('footer', k)"
              @insert-snippet="(s) => insertIntoBand('footer', s)"
              @fill-page-number="fillPageNumber('footer')"
            />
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
                  @update:value="(v: string) => commit((d) => { const b = findBlock(d, selectedBlock?.blockId ?? null); if (b) b.label = v; }, selectedBlock ? `${selectedBlock.blockId}:label` : undefined)"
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
                  @update:value="(v: string) => commit((d) => { const b = findBlock(d, selText?.blockId ?? null); if (b && (b.kind === 'title' || b.kind === 'paragraph')) b.textTemplate = v; }, selText ? `${selText.blockId}:text` : undefined)"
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
                  @update:value="(v: number | null) => commit((d) => { const b = findBlock(d, selText?.blockId ?? null); if (b && (b.kind === 'title' || b.kind === 'paragraph') && v !== null) b.fontSizePt = v; }, selText ? `${selText.blockId}:size` : undefined)"
                />
              </div>
              <template v-if="selText.kind === 'title'">
                <div class="prop-field">
                  <span class="prop-label">对齐方式</span>
                  <AlignButtonGroup
                    size="small"
                    test-id="prop-align"
                    :value="selText.align"
                    :disabled="readonly"
                    @update:value="(v) => editBlock(selText?.blockId, 'title', (b) => { b.align = v; })"
                  />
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
                  @update:value="(v: boolean) => commit((d) => { const b = findBlock(d, selText?.blockId ?? null); if (b && (b.kind === 'title' || b.kind === 'paragraph')) b.keepWithNext = v; })"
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
                    <AlignButtonGroup
                      size="tiny"
                      test-id="prop-col-align"
                      :value="selColumn.align"
                      :disabled="readonly"
                      @update:value="(v) => editSelectedColumn((c) => { c.align = v; })"
                    />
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
                <AlignButtonGroup
                  size="tiny"
                  test-id="prop-image-align"
                  :value="selImage.align"
                  :disabled="readonly"
                  @update:value="(v) => editBlock(selImage?.blockId, 'image', (b) => { b.align = v; })"
                />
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
                <AlignButtonGroup
                  size="tiny"
                  test-id="prop-barcode-align"
                  :value="selBarcode.align"
                  :disabled="readonly"
                  @update:value="(v) => editBlock(selBarcode?.blockId, 'barcode', (b) => { b.align = v; })"
                />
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
.tabular-nums {
  font-variant-numeric: tabular-nums;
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
.tenon-designer__right {
  display: flex;
  flex-direction: column;
  min-height: 0;
  background: #fff;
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
.tenon-designer__panel-scroll {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 10px;
}
.has-error {
  outline: 2px solid var(--tenon-danger);
  outline-offset: -1px;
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

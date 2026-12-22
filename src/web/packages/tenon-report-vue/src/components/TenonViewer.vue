<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, shallowRef, watch } from 'vue';
import * as pdfjsLib from 'pdfjs-dist';
import type { PDFDocumentLoadingTask, PDFDocumentProxy, RenderTask } from 'pdfjs-dist';
import { NAlert, NButton, NEmpty, NIcon, NInputNumber, NSelect, NSpin, NTag, NTooltip } from 'naive-ui';
import {
  AlertCircleOutline,
  ChevronBackOutline,
  ChevronForwardOutline,
  DocumentTextOutline,
  DownloadOutline,
  OpenOutline,
  PrintOutline,
  WarningOutline,
} from '@vicons/ionicons5';
import {
  isViewerStateStale,
  type RenderDiagnostic,
  type ViewerArtifactState,
  type ViewerCriteriaSnapshot,
} from '../types';
import { downloadBlobAsFile } from '../utils';

const props = withDefaults(
  defineProps<{
    /** 当前展示的制品元数据；为 `null` 时显示空状态。 */
    artifact: ViewerArtifactState | null;
    /** 宿主已授权获取的同一份 PDF 原始字节：预览、下载、打印都使用它。 */
    pdfBytes: Uint8Array | null;
    /** 当前表单/模板对应的待应用条件快照，用于判断当前预览是否已过期。 */
    pendingCriteria?: ViewerCriteriaSnapshot | null;
    /** 本次渲染返回的诊断警告或错误列表。 */
    diagnostics?: RenderDiagnostic[];
    /** 是否正在请求生成新预览。 */
    loading?: boolean;
    /** 宿主传入的 `pdfjs-dist` worker 脚本地址（组件包不内置 1MB+ worker 文件）。 */
    workerSrc?: string;
    /** 是否隐藏底部的诊断提示栏。 */
    hideDiagnostics?: boolean;
  }>(),
  {
    pendingCriteria: null,
    diagnostics: () => [],
    loading: false,
    workerSrc: undefined,
    hideDiagnostics: false,
  },
);

const emit = defineEmits<{
  /** 用户触发原始 PDF 下载时发出。 */
  (e: 'download', artifactId: string): void;
  /** 用户触发隐藏 iframe 系统打印时发出。 */
  (e: 'print', artifactId: string): void;
  /** 用户点击诊断条目时发出，便于宿主联动定位控件。 */
  (e: 'select-diagnostic', diagnostic: RenderDiagnostic): void;
}>();

defineSlots<{
  /** 工具栏右侧附加操作插槽，`stale` 表示当前预览结果已过期。 */
  'extra-actions'?: (props: { stale: boolean }) => unknown;
}>();

const ZOOM_OPTIONS = [0.75, 1, 1.25, 1.5].map((z) => ({
  label: `${Math.round(z * 100)}%`,
  value: z,
}));
const CSS_PX_PER_PT = 96 / 72;

const canvasRef = ref<HTMLCanvasElement | null>(null);
const printFrame = ref<HTMLIFrameElement | null>(null);
const pdfDoc = shallowRef<PDFDocumentProxy | null>(null);
const currentPage = ref(1);
const totalPages = ref(0);
const zoom = ref(1);
const renderedPage = ref(0);
const renderError = ref('');
const printUrl = ref('');
const pageInput = ref<number | null>(1);

let loadToken = 0;
let renderToken = 0;
let activeRender: RenderTask | null = null;
let activeLoadingTask: PDFDocumentLoadingTask | null = null;
let workerConfigured = false;

const stale = computed(() => isViewerStateStale(props.artifact, props.pendingCriteria));
const actionsDisabled = computed(() => !props.artifact || !props.pdfBytes || stale.value || props.loading);
const shortSha = computed(() => (props.artifact?.pdfSha256 ?? '').slice(0, 12));
const purposeLabel = computed(() => {
  switch (props.artifact?.purpose) {
    case 'previewSample':
      return '预览';
    case 'formalCandidate':
      return '待归档';
    case 'formalArchive':
      return '已归档';
    default:
      return '';
  }
});

function configureWorker(): void {
  if (workerConfigured) {
    return;
  }

  // 组件包不内置 pdf.js worker（避免把 1MB+ 的文件打进库）；宿主必须通过 workerSrc 提供其构建后的地址。
  const src = props.workerSrc ?? pdfjsLib.GlobalWorkerOptions.workerSrc;
  if (!src) {
    throw new Error('未配置 pdf.js worker：请通过 workerSrc 属性传入 pdfjs-dist/build/pdf.worker.min.mjs 的地址。');
  }

  pdfjsLib.GlobalWorkerOptions.workerSrc = src;
  workerConfigured = true;
}

async function destroyDocument(): Promise<void> {
  activeRender?.cancel();
  activeRender = null;
  const task = activeLoadingTask;
  activeLoadingTask = null;
  pdfDoc.value = null;
  renderedPage.value = 0;
  if (task) {
    await task.destroy();
  }
}

async function loadDocument(bytes: Uint8Array | null): Promise<void> {
  const token = ++loadToken;
  await destroyDocument();
  totalPages.value = 0;
  currentPage.value = 1;
  pageInput.value = 1;
  renderError.value = '';

  if (!bytes || bytes.byteLength === 0) {
    return;
  }

  try {
    configureWorker();
    // pdf.js 会把传入的 ArrayBuffer 转移给 worker 并使其失效，必须传副本，
    // 否则组件持有的原始字节会变成 0 长度，随后的下载与打印就不是同一份文件了。
    const task = pdfjsLib.getDocument({ data: bytes.slice() });
    activeLoadingTask = task;
    const doc = await task.promise;
    if (token !== loadToken) {
      void task.destroy();
      return;
    }

    pdfDoc.value = doc;
    totalPages.value = doc.numPages;
    await nextTick();
    await renderCurrentPage();
  } catch (error) {
    if (token === loadToken) {
      renderError.value = error instanceof Error ? error.message : String(error);
    }
  }
}

async function renderCurrentPage(): Promise<void> {
  const doc = pdfDoc.value;
  const canvas = canvasRef.value;
  if (!doc || !canvas) {
    return;
  }

  const token = ++renderToken;
  activeRender?.cancel();
  const pageNumber = currentPage.value;

  try {
    const page = await doc.getPage(pageNumber);
    if (token !== renderToken) {
      return;
    }

    const ratio = window.devicePixelRatio || 1;
    const viewport = page.getViewport({ scale: zoom.value * CSS_PX_PER_PT * ratio });
    canvas.width = Math.floor(viewport.width);
    canvas.height = Math.floor(viewport.height);
    canvas.style.width = `${Math.floor(viewport.width / ratio)}px`;
    canvas.style.height = `${Math.floor(viewport.height / ratio)}px`;

    const task = page.render({ canvas, viewport });
    activeRender = task;
    await task.promise;
    if (token === renderToken) {
      renderedPage.value = pageNumber;
    }
  } catch (error) {
    if ((error as { name?: string }).name === 'RenderingCancelledException' || token !== renderToken) {
      return;
    }

    renderError.value = error instanceof Error ? error.message : String(error);
  }
}

function goToPage(page: number): void {
  if (totalPages.value === 0) {
    return;
  }

  currentPage.value = Math.min(Math.max(1, Math.trunc(page) || 1), totalPages.value);
  pageInput.value = currentPage.value;
}

function onPageInput(value: number | null): void {
  if (value !== null && Number.isFinite(value)) {
    goToPage(value);
  }
}

function selectDiagnostic(diagnostic: RenderDiagnostic): void {
  if (diagnostic.pageNumber) {
    goToPage(diagnostic.pageNumber);
  }

  emit('select-diagnostic', diagnostic);
}

function pdfBlob(): Blob | null {
  return props.pdfBytes ? new Blob([props.pdfBytes as BlobPart], { type: 'application/pdf' }) : null;
}

function downloadOriginal(): void {
  const blob = pdfBlob();
  if (!blob || actionsDisabled.value || !props.artifact) {
    return;
  }

  downloadBlobAsFile(blob, props.artifact.fileName ?? `${props.artifact.artifactId}.pdf`);
  emit('download', props.artifact.artifactId);
}

function resetPrintUrl(next: string): void {
  if (printUrl.value) {
    URL.revokeObjectURL(printUrl.value);
  }

  printUrl.value = next;
}

function printOriginal(): void {
  const blob = pdfBlob();
  if (!blob || actionsDisabled.value || !props.artifact) {
    return;
  }

  resetPrintUrl(URL.createObjectURL(blob));
  emit('print', props.artifact.artifactId);
}

function onPrintFrameLoad(): void {
  if (!printUrl.value) {
    return;
  }

  const frameWindow = printFrame.value?.contentWindow;
  frameWindow?.focus();
  frameWindow?.print();
}

function openOriginal(): void {
  const blob = pdfBlob();
  if (!blob || actionsDisabled.value) {
    return;
  }

  const url = URL.createObjectURL(blob);
  window.open(url, '_blank', 'noopener');
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

watch(
  () => props.pdfBytes,
  (bytes) => {
    void loadDocument(bytes);
  },
  { immediate: true, flush: 'post' },
);

watch([currentPage, zoom], () => {
  void renderCurrentPage();
});

onBeforeUnmount(() => {
  loadToken += 1;
  void destroyDocument();
  resetPrintUrl('');
});
</script>

<template>
  <section class="tenon-viewer" data-testid="tenon-viewer">
    <header class="tenon-viewer__bar">
      <div class="tenon-viewer__meta" data-testid="viewer-meta">
        <template v-if="artifact">
          <NTag size="small" type="info" :bordered="false" round>{{ purposeLabel }}</NTag>
          <NTag v-if="artifact.templateVersionLabel" size="small" :bordered="false" data-testid="viewer-version">
            {{ artifact.templateVersionLabel }}
          </NTag>
          <span v-if="artifact.datasetLabel" class="tenon-viewer__dataset" data-testid="viewer-dataset">{{ artifact.datasetLabel }}</span>
          <span class="tenon-viewer__stat tabular-nums" data-testid="viewer-pagecount">共 {{ artifact.pageCount }} 页</span>
          <NTooltip trigger="hover">
            <template #trigger>
              <span
                class="tenon-viewer__sha tabular-nums"
                data-testid="viewer-sha"
                :data-sha256="artifact.pdfSha256"
              >
                校验 {{ shortSha }}
              </span>
            </template>
            文件校验码 (SHA-256)：{{ artifact.pdfSha256 }}
          </NTooltip>
        </template>
        <span v-else class="tenon-viewer__empty-meta" data-testid="viewer-empty-meta">暂无预览</span>
        <NTag v-if="loading" size="small" type="warning" :bordered="false" data-testid="viewer-loading">生成中…</NTag>
      </div>
      <div class="tenon-viewer__actions">
        <slot name="extra-actions" :stale="stale" />
        <NTooltip trigger="hover">
          <template #trigger>
            <NButton
              size="small"
              quaternary
              data-testid="viewer-open-original"
              :disabled="actionsDisabled"
              @click="openOriginal"
            >
              <template #icon><NIcon :component="OpenOutline" /></template>
              新窗口打开
            </NButton>
          </template>
          在新标签页打开 PDF
        </NTooltip>
        <NButton
          size="small"
          secondary
          data-testid="viewer-print"
          :disabled="actionsDisabled"
          @click="printOriginal"
        >
          <template #icon><NIcon :component="PrintOutline" /></template>
          打印
        </NButton>
        <NButton
          size="small"
          type="primary"
          secondary
          data-testid="viewer-download"
          :disabled="actionsDisabled"
          @click="downloadOriginal"
        >
          <template #icon><NIcon :component="DownloadOutline" /></template>
          导出 PDF
        </NButton>
      </div>
    </header>

    <NAlert
      v-if="stale"
      type="warning"
      :bordered="false"
      class="tenon-viewer__stale"
      data-testid="viewer-stale-banner"
    >
      模板或参数已调整，当前显示为历史预览，请重新生成后再导出或归档。
    </NAlert>

    <div class="tenon-viewer__nav">
      <div class="tenon-viewer__nav-group">
        <NButton
          size="tiny"
          quaternary
          data-testid="viewer-prev"
          :disabled="currentPage <= 1"
          @click="goToPage(currentPage - 1)"
        >
          <template #icon><NIcon :component="ChevronBackOutline" /></template>
          上一页
        </NButton>
        <span class="tenon-viewer__page-info tabular-nums" data-testid="viewer-page-info" :data-current="currentPage" :data-total="totalPages">
          第 {{ currentPage }} / {{ totalPages }} 页
        </span>
        <NButton
          size="tiny"
          quaternary
          data-testid="viewer-next"
          :disabled="currentPage >= totalPages"
          @click="goToPage(currentPage + 1)"
        >
          下一页
          <template #icon><NIcon :component="ChevronForwardOutline" /></template>
        </NButton>
      </div>

      <div class="tenon-viewer__nav-group">
        <span class="tenon-viewer__nav-label">跳转</span>
        <NInputNumber
          v-model:value="pageInput"
          size="tiny"
          :min="1"
          :max="totalPages || 1"
          :show-button="false"
          class="tenon-viewer__page-input"
          data-testid="viewer-page-input"
          @update:value="onPageInput"
        />
        <span class="tenon-viewer__nav-label">缩放</span>
        <NSelect
          v-model:value="zoom"
          size="tiny"
          :options="ZOOM_OPTIONS"
          class="tenon-viewer__zoom"
          data-testid="viewer-zoom"
        />
      </div>
    </div>

    <div class="tenon-viewer__stage">
      <NSpin :show="loading" class="tenon-viewer__spin">
        <div class="tenon-viewer__canvas-holder">
          <canvas
            v-show="pdfBytes"
            ref="canvasRef"
            data-testid="tenon-pdf-canvas"
            :data-rendered-page="renderedPage"
            :data-page-count="totalPages"
          />
          <div v-if="!pdfBytes && !loading" class="tenon-viewer__empty" data-testid="viewer-placeholder">
            <NEmpty description="点击「生成预览」查看分页效果">
              <template #icon>
                <NIcon :component="DocumentTextOutline" :size="36" color="#94A3B8" />
              </template>
            </NEmpty>
          </div>
          <NAlert v-if="renderError" type="error" class="tenon-viewer__error" data-testid="viewer-render-error">
            预览失败：{{ renderError }}
          </NAlert>
        </div>
      </NSpin>
    </div>

    <div v-if="!hideDiagnostics && diagnostics.length > 0" class="tenon-viewer__diag-wrap" data-testid="viewer-diagnostics">
      <ul class="tenon-viewer__diagnostics">
        <li v-for="(d, index) in diagnostics" :key="index">
          <button
            type="button"
            :class="['tenon-viewer__diag', `is-${d.severity}`]"
            data-testid="diag-item"
            :data-severity="d.severity"
            :data-code="d.code"
            :data-block-id="d.blockId"
            :data-column-id="d.columnId"
            :data-field-key="d.fieldKey"
            @click="selectDiagnostic(d)"
          >
            <NIcon :component="d.severity === 'error' ? AlertCircleOutline : WarningOutline" :size="15" />
            <strong class="tenon-viewer__diag-code">{{ d.code }}</strong>
            <span class="tenon-viewer__diag-msg">{{ d.message }}</span>
            <span v-if="d.suggestion" class="tenon-viewer__diag-suggest" data-testid="diag-suggestion">
              建议：{{ d.suggestion }}
            </span>
            <small v-if="d.pageNumber" class="tenon-viewer__diag-page">第 {{ d.pageNumber }} 页</small>
          </button>
        </li>
      </ul>
    </div>

    <iframe
      ref="printFrame"
      class="tenon-viewer__print-frame"
      title="打印原件"
      aria-hidden="true"
      tabindex="-1"
      :src="printUrl || undefined"
      @load="onPrintFrameLoad"
    />
  </section>
</template>

<style scoped>
.tenon-viewer {
  --tenon-border: var(--tenon-viewer-border, #e2e8f0);
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  background: #fff;
  color: #0f172a;
  font-size: 13px;
}
.tenon-viewer__bar {
  display: flex;
  flex-wrap: wrap;
  gap: 8px 12px;
  align-items: center;
  justify-content: space-between;
  padding: 8px 14px;
  border-bottom: 1px solid var(--tenon-border);
  background: #fff;
  flex-shrink: 0;
}
.tenon-viewer__meta {
  display: flex;
  flex-wrap: wrap;
  gap: 6px 10px;
  align-items: center;
  min-width: 0;
}
.tenon-viewer__dataset {
  color: #334155;
  font-weight: 500;
  max-width: 240px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.tenon-viewer__stat {
  color: #475569;
  font-size: 12px;
}
.tenon-viewer__sha {
  padding: 1px 6px;
  border-radius: 4px;
  background: #f1f5f9;
  color: #475569;
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11px;
  cursor: help;
}
.tenon-viewer__empty-meta {
  color: #94a3b8;
  font-size: 12px;
}
.tenon-viewer__actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
}
.tenon-viewer__stale {
  border-radius: 0;
  border-bottom: 1px solid #fde68a;
  flex-shrink: 0;
}
.tenon-viewer__nav {
  display: flex;
  flex-wrap: wrap;
  gap: 8px 16px;
  align-items: center;
  justify-content: space-between;
  padding: 6px 14px;
  border-bottom: 1px solid var(--tenon-border);
  background: #f8fafc;
  flex-shrink: 0;
}
.tenon-viewer__nav-group {
  display: flex;
  gap: 6px;
  align-items: center;
}
.tenon-viewer__page-info {
  padding: 0 6px;
  color: #334155;
  font-size: 12px;
  font-weight: 500;
}
.tenon-viewer__nav-label {
  color: #64748b;
  font-size: 12px;
}
.tenon-viewer__page-input {
  width: 56px;
}
.tenon-viewer__zoom {
  width: 84px;
}
.tenon-viewer__stage {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 20px;
  background: #e6eaf0;
}
.tenon-viewer__spin {
  min-height: 100%;
}
.tenon-viewer__canvas-holder {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  min-height: 100%;
  gap: 12px;
}
.tenon-viewer__stage canvas {
  background: #fff;
  border-radius: 2px;
  box-shadow: 0 2px 6px rgb(15 23 42 / 10%), 0 12px 32px rgb(15 23 42 / 14%);
}
.tenon-viewer__empty {
  padding: 48px 16px;
}
.tenon-viewer__error {
  max-width: 560px;
}
.tenon-viewer__diag-wrap {
  max-height: 180px;
  overflow: auto;
  padding: 8px 12px;
  border-top: 1px solid var(--tenon-border);
  background: #fff;
  flex-shrink: 0;
}
.tenon-viewer__diagnostics {
  display: grid;
  gap: 6px;
  margin: 0;
  padding: 0;
  list-style: none;
}
.tenon-viewer__diag {
  display: flex;
  flex-wrap: wrap;
  gap: 6px 8px;
  align-items: center;
  width: 100%;
  padding: 7px 10px;
  border: 1px solid var(--tenon-border);
  border-radius: 6px;
  background: #fff;
  color: #334155;
  font-size: 12px;
  text-align: left;
  cursor: pointer;
  transition: background-color 0.15s ease, border-color 0.15s ease;
}
.tenon-viewer__diag:hover {
  background: #f8fafc;
}
.tenon-viewer__diag.is-error {
  border-color: #fecaca;
  background: #fef2f2;
  color: #b91c1c;
}
.tenon-viewer__diag.is-error:hover {
  background: #fee2e2;
}
.tenon-viewer__diag.is-warning {
  border-color: #fde68a;
  background: #fffbeb;
  color: #92400e;
}
.tenon-viewer__diag.is-warning:hover {
  background: #fef3c7;
}
.tenon-viewer__diag-code {
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11px;
}
.tenon-viewer__diag-msg {
  flex: 1;
}
.tenon-viewer__diag-suggest {
  padding: 1px 6px;
  border-radius: 4px;
  background: rgba(15, 23, 42, 0.06);
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11px;
}
.tenon-viewer__diag-page {
  color: #64748b;
}
.tenon-viewer__print-frame {
  position: absolute;
  width: 0;
  height: 0;
  border: 0;
  opacity: 0;
  pointer-events: none;
}
.tabular-nums {
  font-variant-numeric: tabular-nums;
}
</style>

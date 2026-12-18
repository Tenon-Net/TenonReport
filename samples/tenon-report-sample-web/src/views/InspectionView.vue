<script setup lang="ts">
import { computed, ref, shallowRef, watch } from 'vue';
import { NAlert, NButton, NCard, NEmpty, NIcon, NInput, NSelect, NTag } from 'naive-ui';
import { ArchiveOutline, CheckmarkCircleOutline, DownloadOutline, PlayOutline } from '@vicons/ionicons5';
import pdfWorkerSrc from 'pdfjs-dist/build/pdf.worker.min.mjs?url';
import {
  TenonViewer,
  createRequestSequencer,
  isViewerStateStale,
  type RenderDiagnostic,
  type ViewerArtifactState,
  type ViewerCriteriaSnapshot,
} from '@tenon-report/vue';
import {
  ApiError,
  archiveInspection,
  downloadArchiveBytes,
  downloadArtifactBytes,
  listInspectionArchives,
  listInspections,
  listPublishedTemplates,
  renderInspection,
  saveBytesAsFile,
  toViewerArtifact,
  type ArchiveRecord,
  type OrderSummary,
  type PublishedTemplateInfo,
} from '@/api';
import { fingerprint } from '@/lib/criteria';

const props = defineProps<{
  active: boolean;
  role: string;
}>();

const emit = defineEmits<{
  (e: 'error', message: string): void;
  (e: 'info', message: string): void;
  (e: 'clear'): void;
}>();

const inspections = ref<OrderSummary[]>([]);
const publishedTemplates = ref<PublishedTemplateInfo[]>([]);
const selectedInspectionId = ref('INSP-2026-0208');
const selectedTemplateKey = ref('inspection-report-default');
const purposeNote = ref('季度安全复核');
const archives = ref<ArchiveRecord[]>([]);

const artifact = ref<ViewerArtifactState | null>(null);
const pdfBytes = shallowRef<Uint8Array | null>(null);
const diagnostics = ref<RenderDiagnostic[]>([]);
const rendering = ref(false);
const refreshing = ref(false);
const archiving = ref(false);
const archiveMessage = ref('');
const listSequencer = createRequestSequencer();
const archiveListSequencer = createRequestSequencer();
const renderSequencer = createRequestSequencer();
const archiveSubmitSequencer = createRequestSequencer();

const selectedInspection = computed(() => inspections.value.find((o) => o.orderId === selectedInspectionId.value) ?? null);
const latestVersion = computed(
  () => publishedTemplates.value.find((t) => t.templateKey === selectedTemplateKey.value)?.latestVersion ?? 0,
);
const inspectionOptions = computed(() =>
  inspections.value.map((o) => ({
    label: `${o.title}${o.restricted ? '（受限）' : ''}`,
    value: o.orderId,
  })),
);
const templateOptions = computed(() =>
  publishedTemplates.value.map((t) => ({
    label: `${t.name}（最新 v${t.latestVersion}）`,
    value: t.templateKey,
  })),
);

function criteria(): ViewerCriteriaSnapshot {
  return {
    templateKey: selectedTemplateKey.value,
    templateRevision: 'published',
    criteriaHash: fingerprint({
      inspectionId: selectedInspectionId.value,
      snapshot: selectedInspection.value?.snapshotVersion,
      templateKey: selectedTemplateKey.value,
      latestVersion: latestVersion.value,
      purposeNote: purposeNote.value,
    }),
  };
}

const pendingCriteria = computed(criteria);

function testIdProps(id: string): Record<string, string> {
  return { 'data-testid': id };
}

function report(error: unknown): void {
  emit('error', error instanceof ApiError ? error.display : error instanceof Error ? error.message : String(error));
}

async function refresh(): Promise<void> {
  const seq = listSequencer.next();
  const roleAtStart = props.role;
  refreshing.value = true;
  let shouldRefreshArchives = false;
  try {
    const [docList, templateList] = await Promise.all([listInspections(), listPublishedTemplates('inspection-report')]);
    if (!listSequencer.isLatest(seq) || props.role !== roleAtStart) {
      return;
    }

    inspections.value = docList;
    publishedTemplates.value = templateList;
    if (!docList.some((o) => o.orderId === selectedInspectionId.value)) {
      selectedInspectionId.value = docList[0]?.orderId ?? '';
    }
    if (!templateList.some((t) => t.templateKey === selectedTemplateKey.value)) {
      const preferred = templateList.find((t) => t.templateKey.startsWith('inspection-report')) ?? templateList[0];
      selectedTemplateKey.value = preferred?.templateKey ?? '';
    }
    shouldRefreshArchives = Boolean(selectedInspectionId.value);
  } catch (error) {
    if (listSequencer.isLatest(seq) && props.role === roleAtStart) {
      inspections.value = [];
      publishedTemplates.value = [];
      selectedInspectionId.value = '';
      archives.value = [];
      report(error);
    }
    return;
  } finally {
    if (listSequencer.isLatest(seq) && props.role === roleAtStart) {
      refreshing.value = false;
    }
  }

  if (shouldRefreshArchives && listSequencer.isLatest(seq) && props.role === roleAtStart) {
    await refreshArchives();
  }
}

async function refreshArchives(): Promise<void> {
  const seq = archiveListSequencer.next();
  const roleAtStart = props.role;
  const docIdAtStart = selectedInspectionId.value;
  if (!docIdAtStart) {
    archives.value = [];
    return;
  }

  try {
    const list = await listInspectionArchives(docIdAtStart);
    if (!archiveListSequencer.isLatest(seq) || props.role !== roleAtStart || selectedInspectionId.value !== docIdAtStart) {
      return;
    }

    archives.value = list;
  } catch (error) {
    if (archiveListSequencer.isLatest(seq) && props.role === roleAtStart && selectedInspectionId.value === docIdAtStart) {
      archives.value = [];
      report(error);
    }
  }
}

async function generate(): Promise<void> {
  const seq = renderSequencer.next();
  const roleAtStart = props.role;
  const applied = criteria();
  const docId = selectedInspectionId.value;
  if (!docId) {
    return;
  }

  rendering.value = true;
  archiveMessage.value = '';
  // 发起新一次正式生成时立即清空历史预览文件，防止本次失败时残留上一次成功的 PDF
  artifact.value = null;
  pdfBytes.value = null;
  diagnostics.value = [];
  try {
    const response = await renderInspection(docId, selectedTemplateKey.value, undefined, purposeNote.value);
    if (!renderSequencer.isLatest(seq) || props.role !== roleAtStart) {
      return;
    }

    diagnostics.value = response.diagnostics;
    if (!response.success || !response.artifact) {
      artifact.value = null;
      pdfBytes.value = null;
      emit('error', '生成失败，请查看右侧提示信息。');
      return;
    }

    const bytes = await downloadArtifactBytes(response.artifact.artifactId);
    if (!renderSequencer.isLatest(seq) || props.role !== roleAtStart) {
      return;
    }

    emit('clear');
    pdfBytes.value = bytes;
    artifact.value = toViewerArtifact(response.artifact, applied);
    await refreshArchives();
  } catch (error) {
    if (renderSequencer.isLatest(seq) && props.role === roleAtStart) {
      artifact.value = null;
      pdfBytes.value = null;
      report(error);
    }
  } finally {
    if (renderSequencer.isLatest(seq) && props.role === roleAtStart) {
      rendering.value = false;
    }
  }
}

async function confirmArchive(): Promise<void> {
  const current = artifact.value;
  const doc = selectedInspection.value;
  if (
    !current ||
    !doc ||
    rendering.value ||
    refreshing.value ||
    archiving.value ||
    isViewerStateStale(current, pendingCriteria.value)
  ) {
    return;
  }

  const seq = archiveSubmitSequencer.next();
  const roleAtStart = props.role;
  archiving.value = true;
  try {
    const record = await archiveInspection(doc.orderId, current.artifactId, doc.snapshotVersion, `ui-insp-archive-${current.artifactId}`);
    if (!archiveSubmitSequencer.isLatest(seq) || props.role !== roleAtStart) {
      return;
    }

    archiveMessage.value = `已归档 ${record.archiveId}（${record.templateVersionLabel}）`;
    emit('clear');
    await refreshArchives();
  } catch (error) {
    if (archiveSubmitSequencer.isLatest(seq) && props.role === roleAtStart) {
      report(error);
    }
  } finally {
    if (archiveSubmitSequencer.isLatest(seq) && props.role === roleAtStart) {
      archiving.value = false;
    }
  }
}

async function downloadArchive(record: ArchiveRecord): Promise<void> {
  try {
    saveBytesAsFile(await downloadArchiveBytes(record.archiveId), record.fileName);
  } catch (error) {
    report(error);
  }
}

watch(selectedInspectionId, () => {
  archives.value = [];
  if (!refreshing.value) {
    void refreshArchives();
  }
});
watch(
  () => props.role,
  () => {
    listSequencer.next();
    archiveListSequencer.next();
    renderSequencer.next();
    archiveSubmitSequencer.next();
    refreshing.value = false;
    rendering.value = false;
    archiving.value = false;
    inspections.value = [];
    publishedTemplates.value = [];
    selectedInspectionId.value = '';
    artifact.value = null;
    pdfBytes.value = null;
    diagnostics.value = [];
    archiveMessage.value = '';
    archives.value = [];
    if (props.active) {
      void refresh();
    }
  },
);
watch(
  () => props.active,
  (active) => {
    if (active) {
      void refresh();
    }
  },
  { immediate: true },
);
</script>

<template>
  <section class="doc-workbench" data-testid="view-inspection">
    <aside class="doc-sidebar">
      <NCard size="small" title="打印与导出" :bordered="true">
        <template #header-extra>
          <NTag v-if="selectedInspection" size="small" :bordered="false" type="info" data-testid="inspection-snapshot">
            数据版本 {{ selectedInspection.snapshotVersion }}
          </NTag>
        </template>

        <div class="sidebar-form">
          <div class="form-item">
            <span class="form-label">巡检报告</span>
            <NSelect
              v-model:value="selectedInspectionId"
              size="small"
              data-testid="inspection-select"
              :data-value="selectedInspectionId"
              :data-option-count="inspections.length"
              :options="inspectionOptions"
              placeholder="选择巡检报告"
            />
          </div>

          <div class="form-item">
            <span class="form-label">打印模板</span>
            <NSelect
              v-model:value="selectedTemplateKey"
              size="small"
              data-testid="inspection-template-select"
              :data-value="selectedTemplateKey"
              :options="templateOptions"
              placeholder="选择模板"
            />
          </div>

          <div class="form-item">
            <span class="form-label">用途备注</span>
            <NInput
              v-model:value="purposeNote"
              size="small"
              placeholder="例如：季度安全复核"
              :input-props="testIdProps('inspection-purpose-note')"
            />
          </div>

          <NButton
            type="primary"
            block
            data-testid="inspection-generate"
            :loading="rendering"
            :disabled="rendering || refreshing || !selectedInspection"
            @click="generate"
          >
            <template #icon><NIcon :component="PlayOutline" /></template>
            生成预览
          </NButton>

          <NAlert v-if="archiveMessage" type="success" :bordered="false" data-testid="inspection-archive-message">
            {{ archiveMessage }}
          </NAlert>
        </div>
      </NCard>

      <NCard size="small" title="归档记录" :bordered="true" class="archive-card" data-testid="inspection-archive-list">
        <template #header-extra>
          <NTag size="tiny" :bordered="false">{{ archives.length }} 份</NTag>
        </template>

        <NEmpty
          v-if="archives.length === 0"
          size="small"
          description="暂无归档记录"
          data-testid="inspection-archive-empty"
        >
          <template #icon><NIcon :component="ArchiveOutline" /></template>
        </NEmpty>

        <div v-else class="archive-items">
          <div
            v-for="a in archives"
            :key="a.archiveId"
            class="archive-item"
            data-testid="inspection-archive-row"
            :data-archive-id="a.archiveId"
            :data-sha256="a.pdfSha256"
            :data-version="a.templateVersionLabel"
          >
            <div class="archive-item__top">
              <div class="archive-item__tags">
                <NTag size="tiny" type="info" :bordered="false">{{ a.templateVersionLabel }}</NTag>
                <NTag size="tiny" :bordered="false">{{ a.snapshotVersion }}</NTag>
                <span class="archive-item__pages tabular-nums">{{ a.pageCount }} 页</span>
              </div>
              <NButton
                size="tiny"
                secondary
                type="primary"
                :data-testid="`inspection-archive-download-${a.archiveId}`"
                @click="downloadArchive(a)"
              >
                <template #icon><NIcon :component="DownloadOutline" /></template>
                下载
              </NButton>
            </div>
            <div class="archive-item__id tabular-nums">{{ a.archiveId }}</div>
            <div class="archive-item__sha tabular-nums" :title="a.pdfSha256">SHA-256: {{ a.pdfSha256.slice(0, 20) }}…</div>
            <div class="archive-item__time">{{ a.archivedAt }}</div>
          </div>
        </div>
      </NCard>
    </aside>

    <main class="doc-viewer-pane">
      <TenonViewer
        :artifact="artifact"
        :pdf-bytes="pdfBytes"
        :pending-criteria="pendingCriteria"
        :diagnostics="diagnostics"
        :loading="rendering"
        :worker-src="pdfWorkerSrc"
      >
        <template #extra-actions="{ stale }">
          <NButton
            size="small"
            type="primary"
            data-testid="inspection-archive-confirm"
            :loading="archiving"
            :disabled="stale || rendering || refreshing || archiving || !artifact || artifact.purpose !== 'formalCandidate'"
            @click="confirmArchive"
          >
            <template #icon><NIcon :component="CheckmarkCircleOutline" /></template>
            确认归档
          </NButton>
        </template>
      </TenonViewer>
    </main>
  </section>
</template>

<style scoped>
.doc-workbench {
  display: grid;
  grid-template-columns: 360px minmax(0, 1fr);
  height: 100%;
  min-height: 0;
  overflow: hidden;
  background: #f3f5f8;
}
.doc-sidebar {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-height: 0;
  overflow-y: auto;
  padding: 14px;
  border-right: 1px solid #e2e8f0;
  background: #f8fafc;
}
.sidebar-form {
  display: grid;
  gap: 10px;
}
.form-item {
  display: grid;
  gap: 4px;
}
.form-label {
  font-size: 12px;
  font-weight: 500;
  color: #475569;
}
.archive-card {
  flex: 1;
}
.archive-items {
  display: grid;
  gap: 8px;
}
.archive-item {
  display: grid;
  gap: 4px;
  padding: 10px;
  border: 1px solid #e2e8f0;
  border-radius: 7px;
  background: #fcfdff;
}
.archive-item__top {
  display: flex;
  gap: 6px;
  align-items: center;
  justify-content: space-between;
}
.archive-item__tags {
  display: flex;
  gap: 5px;
  align-items: center;
}
.archive-item__pages {
  font-size: 11px;
  color: #64748b;
}
.archive-item__id {
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11px;
  font-weight: 600;
  color: #0f172a;
}
.archive-item__sha {
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11px;
  color: #475569;
}
.archive-item__time {
  font-size: 11px;
  color: #94a3b8;
}
.doc-viewer-pane {
  min-height: 0;
  height: 100%;
  overflow: hidden;
}
</style>

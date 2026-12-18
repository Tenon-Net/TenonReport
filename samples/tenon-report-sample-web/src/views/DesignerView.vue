<script setup lang="ts">
import { computed, onMounted, ref, shallowRef, watch } from 'vue';
import { NButton, NButtonGroup, NEmpty, NIcon, NInput, NPopover, NSelect, NTag } from 'naive-ui';
import {
  AddOutline,
  BrowsersOutline,
  CopyOutline,
  CreateOutline,
  EyeOutline,
  LockClosedOutline,
} from '@vicons/ionicons5';
import pdfWorkerSrc from 'pdfjs-dist/build/pdf.worker.min.mjs?url';
import {
  TenonDesigner,
  TenonViewer,
  createRequestSequencer,
  type BindingMode,
  type DataCatalog,
  type RenderDiagnostic,
  type ReportTemplate,
  type ViewerArtifactState,
  type ViewerCriteriaSnapshot,
} from '@tenon-report/vue';
import {
  ApiError,
  createTemplate,
  downloadArtifactBytes,
  getDesignerSamples,
  getTemplate,
  listTemplates,
  previewDraft,
  publishTemplate,
  saveDraft,
  toViewerArtifact,
  type DemoCatalogKey,
  type DesignerSampleInfo,
  type TemplateSummary,
} from '@/api';
import { fingerprint } from '@/lib/criteria';

const props = withDefaults(
  defineProps<{
    catalog: DataCatalog | null;
    catalogKey: DemoCatalogKey;
    canEdit: boolean;
    previewBindingMode?: BindingMode;
  }>(),
  {
    previewBindingMode: 'compatible',
  },
);

const emit = defineEmits<{
  (e: 'error', message: string): void;
  (e: 'info', message: string): void;
  (e: 'clear'): void;
  (e: 'change-catalog', key: DemoCatalogKey): void;
}>();

const designerRef = ref<InstanceType<typeof TenonDesigner> | null>(null);
const templates = ref<TemplateSummary[]>([]);
const samples = ref<DesignerSampleInfo[]>([]);
const currentKey = ref('');
const template = ref<ReportTemplate | null>(null);
const revision = ref(0);
const publishedVersions = ref<number[]>([]);
const savedSnapshot = ref('');
const savedCatalogKey = ref<DemoCatalogKey | null>('purchase-order');
const selectedSample = ref('');
const newTemplateName = ref('新建空白模板');
const createPopoverOpen = ref(false);
const viewMode = ref<'design' | 'split' | 'preview'>('design');

const diagnostics = ref<RenderDiagnostic[]>([]);
const artifact = ref<ViewerArtifactState | null>(null);
const pdfBytes = shallowRef<Uint8Array | null>(null);
const saving = ref(false);
const publishing = ref(false);
const opening = ref(false);
const previewing = ref(false);
const samplesLoading = ref(false);
const sequencer = createRequestSequencer();
const openSequencer = createRequestSequencer();
const loadSequencer = createRequestSequencer();
const samplesSequencer = createRequestSequencer();

const templateOptions = computed(() =>
  templates.value.map((t) => ({
    label: `${t.name}（r${t.revision}${t.publishedVersions.length ? ` · v${t.publishedVersions[t.publishedVersions.length - 1]}` : ''}）`,
    value: t.templateKey,
  })),
);

function clearPreviewState(): void {
  sequencer.next();
  previewing.value = false;
  artifact.value = null;
  pdfBytes.value = null;
  diagnostics.value = [];
}

async function loadSamplesForCatalog(catalogKey: DemoCatalogKey): Promise<void> {
  if (!props.canEdit) {
    samplesSequencer.next();
    samplesLoading.value = false;
    samples.value = [];
    selectedSample.value = '';
    return;
  }

  const seq = samplesSequencer.next();
  samplesLoading.value = true;
  try {
    const sampleList = await getDesignerSamples(catalogKey);
    if (!samplesSequencer.isLatest(seq) || !props.canEdit || props.catalogKey !== catalogKey) {
      return;
    }

    samples.value = sampleList;
    if (!sampleList.some((s) => s.key === selectedSample.value)) {
      selectedSample.value = sampleList[0]?.key ?? '';
    }
  } catch (error) {
    if (samplesSequencer.isLatest(seq) && props.canEdit && props.catalogKey === catalogKey) {
      report(error);
    }
  } finally {
    if (samplesSequencer.isLatest(seq) && props.catalogKey === catalogKey) {
      samplesLoading.value = false;
    }
  }
}

const dirty = computed(
  () =>
    template.value !== null &&
    (JSON.stringify(template.value) !== savedSnapshot.value || props.catalogKey !== savedCatalogKey.value),
);

const canPreview = computed(
  () =>
    Boolean(template.value) &&
    Boolean(props.catalog) &&
    props.catalog?.catalogKey === props.catalogKey &&
    !samplesLoading.value &&
    Boolean(selectedSample.value) &&
    samples.value.some((s) => s.key === selectedSample.value && s.catalogKey === props.catalogKey),
);

function criteriaOf(tpl: ReportTemplate, sampleKey: string, catalogKey: DemoCatalogKey, bindingMode: BindingMode): ViewerCriteriaSnapshot {
  return {
    templateKey: tpl.templateKey,
    templateRevision: 'draft',
    criteriaHash: fingerprint({ tpl, sampleKey, catalogKey, bindingMode }),
  };
}

const pendingCriteria = computed<ViewerCriteriaSnapshot | null>(() =>
  template.value ? criteriaOf(template.value, selectedSample.value, props.catalogKey, props.previewBindingMode) : null,
);

function testIdProps(id: string): Record<string, string> {
  return { 'data-testid': id };
}

function report(error: unknown): void {
  emit('error', error instanceof ApiError ? error.display : error instanceof Error ? error.message : String(error));
}

async function refreshList(): Promise<void> {
  if (!props.canEdit) {
    return;
  }

  const seq = loadSequencer.next();
  const list = await listTemplates();
  if (!loadSequencer.isLatest(seq) || !props.canEdit) {
    return;
  }
  templates.value = list;
}

async function openTemplate(key: string): Promise<void> {
  if (!key || !props.canEdit || saving.value || publishing.value) {
    return;
  }

  const seq = openSequencer.next();
  opening.value = true;
  try {
    const detail = await getTemplate(key);
    if (!openSequencer.isLatest(seq) || !props.canEdit) {
      return;
    }

    currentKey.value = detail.templateKey;
    template.value = detail.template;
    revision.value = detail.revision;
    publishedVersions.value = detail.publishedVersions;
    savedSnapshot.value = JSON.stringify(detail.template);
    savedCatalogKey.value = detail.catalogKey;
    clearPreviewState();
    emit('clear');
    if (detail.catalogKey === null) {
      emit('info', '该旧版模板尚未关联数据源，请在右上角选择对应业务类型后点击保存。');
    } else if (detail.catalogKey !== props.catalogKey) {
      emit('change-catalog', detail.catalogKey);
    }
  } catch (error) {
    if (openSequencer.isLatest(seq) && props.canEdit) {
      report(error);
    }
  } finally {
    if (openSequencer.isLatest(seq) && props.canEdit) {
      opening.value = false;
    }
  }
}

async function load(): Promise<void> {
  const seq = loadSequencer.next();
  if (!props.canEdit) {
    openSequencer.next();
    samplesSequencer.next();
    clearPreviewState();
    opening.value = false;
    saving.value = false;
    publishing.value = false;
    samplesLoading.value = false;
    templates.value = [];
    samples.value = [];
    selectedSample.value = '';
    currentKey.value = '';
    template.value = null;
    revision.value = 0;
    publishedVersions.value = [];
    savedSnapshot.value = '';
    savedCatalogKey.value = 'purchase-order';
    return;
  }

  const catalogAtStart = props.catalogKey;
  const sampleSeq = samplesSequencer.next();
  samplesLoading.value = true;
  try {
    const [list, sampleList] = await Promise.all([listTemplates(), getDesignerSamples(catalogAtStart)]);
    if (!loadSequencer.isLatest(seq) || !props.canEdit) {
      return;
    }

    templates.value = list;
    if (samplesSequencer.isLatest(sampleSeq) && props.catalogKey === catalogAtStart) {
      samples.value = sampleList;
      if (!sampleList.some((s) => s.key === selectedSample.value)) {
        selectedSample.value = sampleList[0]?.key ?? '';
      }
      samplesLoading.value = false;
    }
    if (!currentKey.value && list.length > 0) {
      const preferred = list.find((t) => t.templateKey === 'purchase-order-default') ?? list[0]!;
      await openTemplate(preferred.templateKey);
    }
  } catch (error) {
    if (samplesSequencer.isLatest(sampleSeq) && props.catalogKey === catalogAtStart) {
      samplesLoading.value = false;
    }
    if (loadSequencer.isLatest(seq) && props.canEdit) {
      report(error);
    }
  }
}

async function createBlank(source?: string): Promise<void> {
  try {
    const name = newTemplateName.value.trim() || (source ? '模板副本' : '新建空白模板');
    const detail = await createTemplate(name, source, props.catalogKey);
    createPopoverOpen.value = false;
    viewMode.value = 'design';
    await refreshList();
    await openTemplate(detail.templateKey);
    emit('info', source ? `已复制模板 ${detail.templateKey}` : `已新建空白模板 ${detail.templateKey}`);
  } catch (error) {
    report(error);
  }
}

async function save(): Promise<number | null> {
  if (!template.value || saving.value || opening.value) {
    return null;
  }

  const keyAtStart = currentKey.value;
  const revisionAtStart = revision.value;
  const catalogAtStart = props.catalogKey;
  const snapshot = JSON.parse(JSON.stringify(template.value)) as ReportTemplate;
  const snapshotJson = JSON.stringify(snapshot);
  saving.value = true;
  try {
    const detail = await saveDraft(keyAtStart, revisionAtStart, snapshot, catalogAtStart);
    if (currentKey.value !== keyAtStart) {
      return null;
    }

    revision.value = detail.revision;
    publishedVersions.value = detail.publishedVersions;
    savedSnapshot.value = snapshotJson;
    savedCatalogKey.value = detail.catalogKey;
    await refreshList();
    emit('info', `已保存草稿（第 ${detail.revision} 版）`);
    return detail.revision;
  } catch (error) {
    report(error);
    return null;
  } finally {
    saving.value = false;
  }
}

async function publish(): Promise<void> {
  if (!template.value || saving.value || publishing.value || opening.value) {
    return;
  }

  const keyAtStart = currentKey.value;
  let revisionToPublish = revision.value;
  if (dirty.value) {
    const savedRevision = await save();
    if (savedRevision === null) {
      return;
    }

    revisionToPublish = savedRevision;
  }

  if (currentKey.value !== keyAtStart || dirty.value) {
    emit('error', '保存期间存在新的未保存修改，请确认保存后再发布。');
    return;
  }

  publishing.value = true;
  try {
    const result = await publishTemplate(keyAtStart, revisionToPublish);
    if (currentKey.value === keyAtStart) {
      publishedVersions.value = [...publishedVersions.value, result.version];
    }

    await refreshList();
    emit('info', `已发布 v${result.version}`);
  } catch (error) {
    report(error);
  } finally {
    publishing.value = false;
  }
}

async function preview(): Promise<void> {
  if (!canPreview.value || !template.value) {
    return;
  }

  const seq = sequencer.next();
  const catalogAtStart = props.catalogKey;
  const modeAtStart = props.previewBindingMode;
  const sampleAtStart = selectedSample.value;
  const requested = JSON.parse(JSON.stringify(template.value)) as ReportTemplate;
  const applied = criteriaOf(requested, sampleAtStart, catalogAtStart, modeAtStart);
  previewing.value = true;
  // 发起新一次预览时立即清空上一轮成功结果，杜绝失败时残留旧 PDF 被误认为本次输出
  artifact.value = null;
  pdfBytes.value = null;
  diagnostics.value = [];
  if (viewMode.value === 'design') {
    viewMode.value = 'split';
  }
  try {
    const response = await previewDraft(currentKey.value, revision.value, requested, sampleAtStart, catalogAtStart);
    if (!sequencer.isLatest(seq) || props.catalogKey !== catalogAtStart) {
      return;
    }

    diagnostics.value = response.diagnostics;
    if (!response.success || !response.artifact) {
      artifact.value = null;
      pdfBytes.value = null;
      emit('error', `生成失败，共 ${response.diagnostics.filter((d) => d.severity === 'error').length} 处问题，请点击下方提示查看定位。`);
      return;
    }

    const bytes = await downloadArtifactBytes(response.artifact.artifactId);
    if (!sequencer.isLatest(seq) || props.catalogKey !== catalogAtStart) {
      return;
    }

    emit('clear');
    pdfBytes.value = bytes;
    artifact.value = toViewerArtifact(response.artifact, applied);
  } catch (error) {
    if (sequencer.isLatest(seq) && props.catalogKey === catalogAtStart) {
      artifact.value = null;
      pdfBytes.value = null;
      report(error);
    }
  } finally {
    if (sequencer.isLatest(seq)) {
      previewing.value = false;
    }
  }
}

function onSelectDiagnostic(diagnostic: RenderDiagnostic): void {
  if (viewMode.value === 'preview') {
    viewMode.value = 'split';
  }
  designerRef.value?.focusDiagnostic(diagnostic);
}

watch(() => props.canEdit, () => void load());
watch(
  () => props.catalogKey,
  (next) => {
    clearPreviewState();
    samples.value = [];
    selectedSample.value = '';
    if (props.canEdit) {
      void loadSamplesForCatalog(next);
    } else {
      samplesSequencer.next();
      samplesLoading.value = false;
    }
  },
  { flush: 'sync' },
);
onMounted(() => void load());
</script>

<template>
  <section class="designer-view" data-testid="view-designer">
    <div v-if="!canEdit" class="denied-state" data-testid="designer-no-permission">
      <NEmpty description="当前账号暂无模板编辑权限，请切换为管理员或模板设计员。">
        <template #icon>
          <NIcon :component="LockClosedOutline" :size="40" color="#DC2626" />
        </template>
      </NEmpty>
    </div>

    <TenonDesigner
      v-else-if="template && catalog && catalog.catalogKey === catalogKey"
      ref="designerRef"
      v-model:template="template"
      v-model:selected-sample-key="selectedSample"
      :catalog="catalog"
      :diagnostics="diagnostics"
      :samples="samples"
      :revision="revision"
      :saving="saving || publishing || opening"
      :previewing="previewing || samplesLoading || !selectedSample"
      :view-mode="viewMode"
      :binding-mode="previewBindingMode"
      :hide-create-actions="true"
      @save="save()"
      @publish="publish"
      @preview="preview"
      @create-blank="createBlank()"
      @duplicate="createBlank(currentKey)"
    >
      <template #toolbar-left>
        <NSelect
          size="small"
          class="template-select"
          data-testid="designer-template-select"
          :data-value="currentKey"
          :value="currentKey"
          :options="templateOptions"
          :disabled="saving || publishing"
          @update:value="(v: string) => openTemplate(v)"
        />

        <NPopover v-model:show="createPopoverOpen" trigger="click" placement="bottom-start" :width="260">
          <template #trigger>
            <NButton size="small" secondary data-testid="designer-create-trigger">
              <template #icon><NIcon :component="AddOutline" /></template>
              新建 / 复制
            </NButton>
          </template>
          <div class="create-popover">
            <div class="create-popover__title">新建或复制模板</div>
            <NInput
              v-model:value="newTemplateName"
              size="small"
              placeholder="输入新模板名称"
              :input-props="testIdProps('host-new-template-name')"
            />
            <div class="create-popover__actions">
              <NButton size="small" type="primary" data-testid="designer-create-blank" @click="createBlank()">
                <template #icon><NIcon :component="AddOutline" /></template>
                空白模板
              </NButton>
              <NButton size="small" secondary data-testid="designer-duplicate" @click="createBlank(currentKey)">
                <template #icon><NIcon :component="CopyOutline" /></template>
                复制当前
              </NButton>
            </div>
          </div>
        </NPopover>

        <NTag v-if="publishedVersions.length" size="small" type="success" :bordered="false" data-testid="designer-published">
          已发布 {{ publishedVersions.map((v) => `v${v}`).join(' / ') }}
        </NTag>
        <NTag v-if="dirty" size="small" type="warning" :bordered="false" data-testid="designer-dirty">未保存</NTag>
      </template>

      <template #toolbar-center>
        <NButtonGroup size="small" class="mode-switch">
          <NButton
            :type="viewMode === 'design' ? 'primary' : 'default'"
            :secondary="viewMode === 'design'"
            data-testid="mode-design"
            @click="viewMode = 'design'"
          >
            <template #icon><NIcon :component="CreateOutline" /></template>
            设计
          </NButton>
          <NButton
            :type="viewMode === 'split' ? 'primary' : 'default'"
            :secondary="viewMode === 'split'"
            data-testid="mode-split"
            @click="viewMode = 'split'"
          >
            <template #icon><NIcon :component="BrowsersOutline" /></template>
            分屏
          </NButton>
          <NButton
            :type="viewMode === 'preview' ? 'primary' : 'default'"
            :secondary="viewMode === 'preview'"
            data-testid="mode-preview"
            @click="viewMode = 'preview'"
          >
            <template #icon><NIcon :component="EyeOutline" /></template>
            预览
          </NButton>
        </NButtonGroup>
      </template>

      <template #preview-pane>
        <TenonViewer
          :artifact="artifact"
          :pdf-bytes="pdfBytes"
          :pending-criteria="pendingCriteria"
          :diagnostics="diagnostics"
          :loading="previewing"
          :worker-src="pdfWorkerSrc"
          @select-diagnostic="onSelectDiagnostic"
        />
      </template>
    </TenonDesigner>
  </section>
</template>

<style scoped>
.designer-view {
  height: 100%;
  width: 100%;
  min-height: 0;
  overflow: hidden;
}
.denied-state {
  display: flex;
  align-items: center;
  justify-content: center;
  height: 100%;
  background: #f3f5f8;
}
.template-select {
  width: 220px;
}
.create-popover {
  display: grid;
  gap: 10px;
}
.create-popover__title {
  font-size: 13px;
  font-weight: 600;
  color: #0f172a;
}
.create-popover__actions {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}
</style>

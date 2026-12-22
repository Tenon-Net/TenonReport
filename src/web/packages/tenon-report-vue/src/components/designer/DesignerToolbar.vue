<script setup lang="ts">
import { NButton, NDivider, NIcon, NSelect, NTag, NTooltip } from 'naive-ui';
import {
  AddOutline,
  ArrowRedoOutline,
  ArrowUndoOutline,
  CloudUploadOutline,
  CopyOutline,
  PlayOutline,
  SaveOutline,
} from '@vicons/ionicons5';
import type { BindingMode } from '../../types';

defineProps<{
  templateName: string;
  revision?: number;
  bindingMode?: BindingMode;
  errorCount: number;
  warningCount: number;
  hideCreateActions: boolean;
  canUndo: boolean;
  canRedo: boolean;
  readonly: boolean;
  selectedSampleKey?: string;
  sampleOptions: Array<{ label: string; value: string }>;
  previewing: boolean;
  saving: boolean;
}>();

const emit = defineEmits<{
  (e: 'create-blank'): void;
  (e: 'duplicate'): void;
  (e: 'undo'): void;
  (e: 'redo'): void;
  (e: 'update:selectedSampleKey', value: string): void;
  (e: 'preview'): void;
  (e: 'save'): void;
  (e: 'publish'): void;
}>();

defineSlots<{
  'toolbar-left'?: () => unknown;
  'toolbar-center'?: () => unknown;
}>();
</script>

<template>
  <header class="tenon-designer__toolbar" data-testid="designer-toolbar">
    <div class="tenon-designer__tb-left">
      <slot name="toolbar-left" />
      <strong class="tenon-designer__name" data-testid="designer-template-name">{{ templateName }}</strong>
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
          <NButton size="small" quaternary data-testid="designer-undo" :disabled="!canUndo || readonly" @click="emit('undo')">
            <template #icon><NIcon :component="ArrowUndoOutline" /></template>
          </NButton>
        </template>
        撤销
      </NTooltip>
      <NTooltip trigger="hover">
        <template #trigger>
          <NButton size="small" quaternary data-testid="designer-redo" :disabled="!canRedo || readonly" @click="emit('redo')">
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
</template>

<style scoped>
.tabular-nums {
  font-variant-numeric: tabular-nums;
}
.tenon-designer__toolbar {
  display: flex;
  flex-wrap: nowrap;
  gap: 10px;
  align-items: center;
  justify-content: space-between;
  height: 48px;
  padding: 0 14px;
  border-bottom: 1px solid var(--tenon-border, #e2e8f0);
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
</style>

<script setup lang="ts">
import { NButton, NIcon, NInput, NTag } from 'naive-ui';
import {
  AddOutline,
  BarcodeOutline,
  CheckboxOutline,
  CreateOutline,
  DocumentOutline,
  DocumentTextOutline,
  GridOutline,
  ImageOutline,
  LayersOutline,
  ListOutline,
  QrCodeOutline,
  ReaderOutline,
  SearchOutline,
} from '@vicons/ionicons5';
import type { FlatTreeBlock } from '../../composables/useScopedCatalog';
import {
  createBarcodeBlock,
  createCheckGroupBlock,
  createFieldGridBlock,
  createGroupFromCollection,
  createImageBlock,
  createParagraphBlock,
  createQrCodeBlock,
  createSignatureGridBlock,
  createTitleBlock,
} from '../../templateOps';
import type { FieldDescriptor, ReportBlock } from '../../types';
import { BLOCK_KIND_LABEL, FIELD_DRAG_TYPE } from './designerConstants';

defineProps<{
  leftTab: 'fields' | 'structure';
  fieldSearch: string;
  filteredScalarFields: FieldDescriptor[];
  filteredCollectionFields: FieldDescriptor[];
  scalarFields: FieldDescriptor[];
  firstStringFieldKey: string;
  flatTreeBlocks: FlatTreeBlock[];
  selectedBlockId: string | null;
  selectedColumnId: string | null;
  errorBlockIds: Set<string>;
  errorColumnKeys: Set<string>;
  readonly: boolean;
}>();

const emit = defineEmits<{
  (e: 'update:leftTab', value: 'fields' | 'structure'): void;
  (e: 'update:fieldSearch', value: string): void;
  (e: 'add-field', field: FieldDescriptor): void;
  (e: 'add-block', block: ReportBlock): void;
  (e: 'select-page'): void;
  (e: 'select-block', blockId: string, columnId?: string | null): void;
  (e: 'move-block', blockId: string, delta: -1 | 1): void;
  (e: 'remove-block', blockId: string): void;
}>();

function onFieldDragStart(event: DragEvent, field: FieldDescriptor): void {
  event.dataTransfer?.setData(FIELD_DRAG_TYPE, field.fieldKey);
  event.dataTransfer?.setData('text/plain', field.fieldKey);
}
</script>

<template>
  <aside class="tenon-designer__left" data-testid="designer-left">
    <div class="tenon-designer__tabs" role="tablist">
      <button
        type="button"
        role="tab"
        class="seg-tab"
        data-testid="tab-fields"
        :aria-selected="leftTab === 'fields'"
        :class="{ active: leftTab === 'fields' }"
        @click="emit('update:leftTab', 'fields')"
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
        @click="emit('update:leftTab', 'structure')"
      >
        <NIcon :component="LayersOutline" :size="14" />
        页面结构
      </button>
    </div>

    <div v-if="leftTab === 'fields'" class="tenon-designer__panel-scroll" data-testid="field-dictionary">
      <NInput
        :value="fieldSearch"
        size="small"
        clearable
        placeholder="搜索字段名称或编码…"
        class="field-search"
        @update:value="(v: string) => emit('update:fieldSearch', v)"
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
            @click="emit('add-field', f)"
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
          class="field-row"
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
              @click="emit('add-field', f)"
            >
              + 明细表
            </NButton>
            <NButton
              size="tiny"
              secondary
              :data-testid="`add-group-${f.fieldKey}`"
              :disabled="readonly"
              @click="emit('add-block', createGroupFromCollection(f))"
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
        <NButton size="tiny" secondary data-testid="add-title" :disabled="readonly" @click="emit('add-block', createTitleBlock())">
          <template #icon><NIcon :component="ReaderOutline" /></template>
          标题
        </NButton>
        <NButton size="tiny" secondary data-testid="add-paragraph" :disabled="readonly" @click="emit('add-block', createParagraphBlock())">
          <template #icon><NIcon :component="DocumentTextOutline" /></template>
          段落
        </NButton>
        <NButton size="tiny" secondary data-testid="add-fieldgrid" :disabled="readonly" @click="emit('add-block', createFieldGridBlock())">
          <template #icon><NIcon :component="GridOutline" /></template>
          主表字段
        </NButton>
        <NButton size="tiny" secondary data-testid="add-image" :disabled="readonly" @click="emit('add-block', createImageBlock())">
          <template #icon><NIcon :component="ImageOutline" /></template>
          图片
        </NButton>
        <NButton
          size="tiny"
          secondary
          data-testid="add-barcode"
          :disabled="readonly"
          @click="emit('add-block', createBarcodeBlock(firstStringFieldKey))"
        >
          <template #icon><NIcon :component="BarcodeOutline" /></template>
          条形码
        </NButton>
        <NButton
          size="tiny"
          secondary
          data-testid="add-qrcode"
          :disabled="readonly"
          @click="emit('add-block', createQrCodeBlock(firstStringFieldKey))"
        >
          <template #icon><NIcon :component="QrCodeOutline" /></template>
          二维码
        </NButton>
        <NButton
          size="tiny"
          secondary
          data-testid="add-checkgroup"
          :disabled="readonly"
          @click="emit('add-block', createCheckGroupBlock(scalarFields[0]?.fieldKey ?? ''))"
        >
          <template #icon><NIcon :component="CheckboxOutline" /></template>
          勾选组
        </NButton>
        <NButton size="tiny" secondary data-testid="add-signature" :disabled="readonly" @click="emit('add-block', createSignatureGridBlock())">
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
          @click="emit('select-page')"
        >
          <NIcon :component="DocumentOutline" :size="14" />
          <span>页面与页眉页脚</span>
        </button>
        <div v-for="entry in flatTreeBlocks" :key="entry.block.blockId" :style="{ paddingLeft: `${entry.depth * 14}px` }">
          <button
            type="button"
            class="tree-item"
            :class="{
              active: selectedBlockId === entry.block.blockId && !selectedColumnId,
              error: errorBlockIds.has(entry.block.blockId),
            }"
            :data-testid="`tree-block-${entry.block.blockId}`"
            @click="emit('select-block', entry.block.blockId)"
          >
            <span class="tree-kind">{{ BLOCK_KIND_LABEL[entry.block.kind] }}</span>
            <span class="tree-label">{{ entry.block.label }}</span>
          </button>
          <div v-if="selectedBlockId === entry.block.blockId" class="tree-actions">
            <NButton size="tiny" quaternary data-testid="block-up" :disabled="entry.index === 0 || readonly" @click="emit('move-block', entry.block.blockId, -1)">
              上移
            </NButton>
            <NButton size="tiny" quaternary data-testid="block-down" :disabled="entry.index === entry.siblingCount - 1 || readonly" @click="emit('move-block', entry.block.blockId, 1)">
              下移
            </NButton>
            <NButton size="tiny" quaternary type="error" data-testid="block-remove" :disabled="readonly" @click="emit('remove-block', entry.block.blockId)">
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
              @click="emit('select-block', entry.block.blockId, c.columnId)"
            >
              列：{{ c.headerText }}
            </button>
          </template>
        </div>
      </div>
    </div>
  </aside>
</template>

<style scoped>
.tenon-designer__left {
  display: flex;
  flex-direction: column;
  min-height: 0;
  background: #fff;
  border-right: 1px solid var(--tenon-border, #e2e8f0);
}
.tenon-designer__tabs {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 4px;
  padding: 8px;
  border-bottom: 1px solid var(--tenon-border, #e2e8f0);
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
  color: var(--tenon-accent, #2563eb);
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
  border: 1px solid var(--tenon-border, #e2e8f0);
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
.col-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 5px;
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
  color: var(--tenon-accent, #2563eb);
  font-weight: 600;
}
.tree-item.error {
  color: var(--tenon-danger, #dc2626);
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
</style>

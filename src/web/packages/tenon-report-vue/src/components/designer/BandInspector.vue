<script setup lang="ts">
import { NButton, NInput, NInputNumber, NSelect } from 'naive-ui';
import type { HeaderFooterBand } from '../../types';
import { testIdProps } from '../../utils';
import { BAND_SIDES, BAND_SIDE_LABEL, type BandName, type BandSideKey } from './designerConstants';

const props = defineProps<{
  band: BandName;
  title: string;
  data: HeaderFooterBand | undefined;
  activeSide: BandSideKey;
  focusedTarget: string | null;
  insertField: string | null;
  fieldOptions: Array<{ label: string; value: string }>;
  errorBlockIds: Set<string>;
  errorColumnKeys: Set<string>;
  warningColumnKeys: Set<string>;
  readonly: boolean;
}>();

const emit = defineEmits<{
  (e: 'edit-text', side: BandSideKey, value: string): void;
  (e: 'edit-number', prop: 'fontSizePt' | 'heightMm', value: number | null): void;
  (e: 'capture-cursor', side: BandSideKey, event: Event): void;
  (e: 'insert-field', fieldKey: string | null): void;
  (e: 'insert-snippet', snippet: string): void;
  (e: 'fill-page-number'): void;
}>();

const bandId = () => `page-${props.band}`;
const sideLabelPrefix = () => (props.band === 'header' ? '页眉' : '页脚');
</script>

<template>
  <div
    class="prop-section"
    :class="{ 'has-error': errorBlockIds.has(bandId()) }"
    :data-testid="`prop-section-${band}`"
  >
    <div class="prop-section__head-row">
      <div class="prop-section__title">{{ title }}</div>
      <span class="band-active-hint" :data-testid="`${band}-active-target`">
        当前区域：{{ BAND_SIDE_LABEL[activeSide] }}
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
          :input-props="testIdProps(`prop-${band}-fontsize`)"
          :value="data?.fontSizePt ?? 8.5"
          :disabled="readonly"
          @update:value="(v: number | null) => emit('edit-number', 'fontSizePt', v)"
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
          :input-props="testIdProps(`prop-${band}-height`)"
          :value="data?.heightMm ?? 8"
          :disabled="readonly"
          @update:value="(v: number | null) => emit('edit-number', 'heightMm', v)"
        />
      </div>
    </div>
    <div class="band-insert-bar">
      <NSelect
        size="small"
        :data-testid="`prop-${band}-insert-field`"
        :virtual-scroll="false"
        :value="insertField"
        :options="fieldOptions"
        placeholder="在当前位置插入字段..."
        :disabled="readonly || fieldOptions.length === 0"
        @update:value="(v: string | null) => emit('insert-field', v)"
      />
      <div class="band-insert-vars">
        <NButton size="tiny" secondary :data-testid="`prop-${band}-insert-page`" :disabled="readonly" @click="emit('insert-snippet', '{page}')">
          + 页码 {page}
        </NButton>
        <NButton size="tiny" secondary :data-testid="`prop-${band}-insert-total`" :disabled="readonly" @click="emit('insert-snippet', '{totalPages}')">
          + 总页数 {totalPages}
        </NButton>
        <NButton size="tiny" secondary :data-testid="`prop-${band}-fill`" :disabled="readonly" @click="emit('fill-page-number')">
          插入页码
        </NButton>
      </div>
    </div>
    <div
      v-for="side in BAND_SIDES"
      :key="`${band}-${side.key}`"
      class="prop-field band-region-field"
      :class="{
        'is-focused-region': focusedTarget === `${bandId()}:${side.short}`,
        'has-error': errorColumnKeys.has(`${bandId()}:${side.short}`),
        'has-warning': !errorColumnKeys.has(`${bandId()}:${side.short}`) && warningColumnKeys.has(`${bandId()}:${side.short}`),
      }"
      :data-testid="`band-field-${bandId()}-${side.short}`"
      @focusin="emit('capture-cursor', side.key, $event)"
      @keyup="emit('capture-cursor', side.key, $event)"
      @mouseup="emit('capture-cursor', side.key, $event)"
    >
      <span class="prop-label">{{ sideLabelPrefix() }}{{ side.label }}</span>
      <NInput
        size="small"
        type="textarea"
        :autosize="{ minRows: 1, maxRows: 4 }"
        :input-props="testIdProps(`prop-${band}-${side.short}`)"
        :value="data?.[side.key] ?? ''"
        placeholder="可输入静态文字、换行，或插入 {{字段}} 与 {page}"
        :disabled="readonly"
        @update:value="(v: string) => emit('edit-text', side.key, v)"
      />
    </div>
  </div>
</template>

<style scoped>
.prop-section {
  display: grid;
  gap: 8px;
  padding: 10px 12px;
  border-bottom: 1px solid var(--tenon-border, #e2e8f0);
}
.prop-section.has-error {
  box-shadow: inset 3px 0 0 #dc2626;
  background: #fef2f2;
}
.prop-section__title {
  font-size: 11px;
  font-weight: 700;
  color: #475569;
  letter-spacing: 0.02em;
}
.prop-section__head-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}
.prop-grid-2 {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px;
}
.prop-field {
  display: grid;
  gap: 4px;
}
.prop-label {
  font-size: 11px;
  color: #64748b;
}
.band-active-hint {
  font-size: 11px;
  color: #2563eb;
  font-weight: 500;
}
.band-insert-bar {
  display: grid;
  gap: 6px;
  padding: 6px 8px;
  border: 1px solid #e2e8f0;
  border-radius: 6px;
  background: #f8fafc;
}
.band-insert-vars {
  display: flex;
  flex-wrap: wrap;
  gap: 5px;
}
.band-region-field {
  padding: 4px 6px;
  margin: 0 -6px;
  border: 1px solid transparent;
  border-radius: 6px;
  transition: border-color 0.15s ease, background-color 0.15s ease;
}
.band-region-field.is-focused-region {
  border-color: #93c5fd;
  background: #eff6ff;
}
.band-region-field.has-error {
  border-color: #dc2626;
  background: #fef2f2;
}
.band-region-field.has-warning {
  border-color: #f59e0b;
  background: #fffbeb;
}
</style>

<script setup lang="ts">
import type { CSSProperties } from 'vue';
import { NEmpty, NIcon } from 'naive-ui';
import { ArrowDownOutline, ArrowUpOutline, BarcodeOutline, QrCodeOutline, TrashOutline } from '@vicons/ionicons5';
import type { BarcodeBlock, ImageBlock, ReportTemplate, SignatureGridBlock, SignatureSlot, TableColumn } from '../../types';
import { BLOCK_KIND_LABEL, type BandName, type BandSideKey } from './designerConstants';

defineProps<{
  template: ReportTemplate;
  pageSizeBadgeLabel: string;
  effectivePageWidthMm: number;
  effectivePageHeightMm: number;
  paperCustomStyle?: CSSProperties;
  selectedBlockId: string | null;
  selectedColumnId: string | null;
  errorBlockIds: Set<string>;
  warningBlockIds: Set<string>;
  errorColumnKeys: Set<string>;
  readonly: boolean;
}>();

const emit = defineEmits<{
  (e: 'canvas-drop', event: DragEvent): void;
  (e: 'select-page'): void;
  (e: 'focus-band', band: BandName, side: BandSideKey): void;
  (e: 'select-block', blockId: string, columnId?: string | null): void;
  (e: 'move-block', blockId: string, delta: -1 | 1): void;
  (e: 'remove-block', blockId: string): void;
}>();

function sampleCell(column: TableColumn): string {
  return column.fieldKey === '@rowNumber' ? '1' : `{{${column.fieldKey}}}`;
}

function imageSourceLabel(block: ImageBlock): string {
  return block.resourceKey ? block.resourceKey : `{${block.resourceKeyField ?? ''}}`;
}

function barcodeSourceLabel(block: BarcodeBlock): string {
  if (block.fieldKey) {
    return `{{${block.fieldKey}}}`;
  }
  return block.valueTemplate || '（未设置内容）';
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
</script>

<template>
  <main class="tenon-designer__canvas-wrap">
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
      @drop="emit('canvas-drop', $event)"
      @click.self="emit('select-page')"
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
          @click.stop="emit('focus-band', 'header', 'leftText')"
        >{{ template.header.leftText }}</span>
        <span
          class="band-cell band-cell--center"
          :class="{ 'has-error': errorColumnKeys.has('page-header:center') }"
          @click.stop="emit('focus-band', 'header', 'centerText')"
        >{{ template.header.centerText }}</span>
        <span
          class="band-cell band-cell--right"
          :class="{ 'has-error': errorColumnKeys.has('page-header:right') }"
          @click.stop="emit('focus-band', 'header', 'rightText')"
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
        @click.stop="emit('select-block', b.blockId)"
      >
        <div class="block-floating-bar">
          <span class="block-floating-tag">{{ BLOCK_KIND_LABEL[b.kind] }}</span>
          <button
            type="button"
            class="mini-icon-btn"
            title="上移"
            :disabled="bIdx === 0 || readonly"
            @click.stop="emit('move-block', b.blockId, -1)"
          >
            <NIcon :component="ArrowUpOutline" :size="12" />
          </button>
          <button
            type="button"
            class="mini-icon-btn"
            title="下移"
            :disabled="bIdx === template.blocks.length - 1 || readonly"
            @click.stop="emit('move-block', b.blockId, 1)"
          >
            <NIcon :component="ArrowDownOutline" :size="12" />
          </button>
          <button
            type="button"
            class="mini-icon-btn danger"
            title="删除"
            :disabled="readonly"
            @click.stop="emit('remove-block', b.blockId)"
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
                @click.stop="emit('select-block', b.blockId, c.columnId)"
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
              @click.stop="emit('select-block', child.blockId)"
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
                      @click.stop="emit('select-block', child.blockId, c.columnId)"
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
          @click.stop="emit('focus-band', 'footer', 'leftText')"
        >{{ template.footer.leftText }}</span>
        <span
          class="band-cell band-cell--center"
          :class="{ 'has-error': errorColumnKeys.has('page-footer:center') }"
          @click.stop="emit('focus-band', 'footer', 'centerText')"
        >{{ template.footer.centerText }}</span>
        <span
          class="band-cell band-cell--right"
          :class="{ 'has-error': errorColumnKeys.has('page-footer:right') }"
          @click.stop="emit('focus-band', 'footer', 'rightText')"
        >{{ template.footer.rightText }}</span>
      </div>
    </div>
  </main>
</template>

<style scoped>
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
  border: 1px solid var(--tenon-border, #e2e8f0);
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
.band-header {
  border-bottom: 1px dashed #e2e8f0;
}
.band-footer {
  margin-top: 8px;
  border-top: 1px dashed #e2e8f0;
}
.band.has-warning,
.block.has-warning {
  border-color: #f59e0b;
  background: #fffbeb;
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
  border-color: var(--tenon-accent, #2563eb);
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
  outline: 2px solid var(--tenon-danger, #dc2626);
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
  outline: 2px solid var(--tenon-accent, #2563eb);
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
</style>

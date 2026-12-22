<script setup lang="ts">
import { archiveInspection, listInspectionArchives, listInspections, renderInspection } from '@/api';
import DocumentWorkbench from '@/components/DocumentWorkbench.vue';

defineProps<{
  active: boolean;
  role: string;
}>();

const emit = defineEmits<{
  (e: 'error', message: string): void;
  (e: 'clear'): void;
}>();

const matchInspectionTemplate = (templateKey: string) => templateKey.startsWith('inspection-report');
</script>

<template>
  <DocumentWorkbench
    :active="active"
    :role="role"
    catalog-key="inspection-report"
    default-document-id="INSP-2026-0208"
    default-template-key="inspection-report-default"
    default-purpose-note="季度安全复核"
    view-test-id="view-inspection"
    doc-prefix="inspection"
    archive-prefix="inspection-archive"
    document-label="巡检报告"
    document-placeholder="选择巡检报告"
    purpose-placeholder="例如：季度安全复核"
    :match-template-fallback="matchInspectionTemplate"
    :list-documents="listInspections"
    :render-document="renderInspection"
    :archive-document="archiveInspection"
    :list-document-archives="listInspectionArchives"
    @error="emit('error', $event)"
    @clear="emit('clear')"
  />
</template>

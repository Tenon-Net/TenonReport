<script setup lang="ts">
import { archiveOrder, listArchives, listOrders, renderOrder } from '@/api';
import DocumentWorkbench from '@/components/DocumentWorkbench.vue';

defineProps<{
  active: boolean;
  role: string;
}>();

const emit = defineEmits<{
  (e: 'error', message: string): void;
  (e: 'clear'): void;
}>();
</script>

<template>
  <DocumentWorkbench
    :active="active"
    :role="role"
    catalog-key="purchase-order"
    default-document-id="PO-2026-0005"
    default-template-key="purchase-order-default"
    default-purpose-note="月度对账"
    view-test-id="view-order"
    doc-prefix="order"
    archive-prefix="archive"
    document-label="采购单"
    document-placeholder="选择单据"
    purpose-placeholder="例如：月度对账"
    :list-documents="listOrders"
    :render-document="renderOrder"
    :archive-document="archiveOrder"
    :list-document-archives="listArchives"
    @error="emit('error', $event)"
    @clear="emit('clear')"
  />
</template>

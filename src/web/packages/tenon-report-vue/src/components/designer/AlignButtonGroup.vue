<script setup lang="ts">
import { NButton, NButtonGroup } from 'naive-ui';
import type { TextAlign } from '../../types';
import { ALIGN_OPTIONS } from './designerConstants';

withDefaults(
  defineProps<{
    value: TextAlign;
    testId: string;
    size?: 'tiny' | 'small';
    disabled?: boolean;
  }>(),
  {
    size: 'tiny',
    disabled: false,
  },
);

const emit = defineEmits<{
  (e: 'update:value', value: TextAlign): void;
}>();
</script>

<template>
  <NButtonGroup :size="size" :data-testid="testId" :data-value="value">
    <NButton
      v-for="o in ALIGN_OPTIONS"
      :key="o.value"
      :type="value === o.value ? 'primary' : 'default'"
      :secondary="value === o.value"
      :disabled="disabled"
      @click="emit('update:value', o.value)"
    >
      {{ o.label }}
    </NButton>
  </NButtonGroup>
</template>

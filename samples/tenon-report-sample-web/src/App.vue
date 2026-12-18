<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue';
import {
  NAlert,
  NButton,
  NConfigProvider,
  NIcon,
  NInput,
  NMessageProvider,
  NPopover,
  NSelect,
  dateZhCN,
  zhCN,
} from 'naive-ui';
import {
  ClipboardOutline,
  ColorPaletteOutline,
  FolderOutline,
  PersonOutline,
  ReceiptOutline,
  SettingsOutline,
} from '@vicons/ionicons5';
import { createRequestSequencer, type BindingMode, type DataCatalog } from '@tenon-report/vue';
import {
  ApiError,
  getCatalog,
  getHostBindingPolicy,
  renameCatalogField,
  setCurrentRole,
  updateHostBindingPolicy,
  type DemoCatalogKey,
  type DemoRole,
} from '@/api';
import { tenonThemeOverrides } from '@/theme';
import DesignerView from '@/views/DesignerView.vue';
import InspectionView from '@/views/InspectionView.vue';
import OrderView from '@/views/OrderView.vue';

const view = ref<'designer' | 'order' | 'inspection'>('designer');
const role = ref<DemoRole>('admin');
const catalogKey = ref<DemoCatalogKey>('purchase-order');
const catalog = ref<DataCatalog | null>(null);
const previewBindingMode = ref<BindingMode>('compatible');
const errorMessage = ref('');
const infoMessage = ref('');
const renameKey = ref('quantity');
const renameLabel = ref('');
const catalogSequencer = createRequestSequencer();

const canEdit = computed(() => role.value === 'admin' || role.value === 'template-editor');

const catalogOptions = [
  { label: '采购订单', value: 'purchase-order' },
  { label: '巡检报告', value: 'inspection-report' },
];

const roleOptions = [
  { label: '管理员', value: 'admin' },
  { label: '模板设计员', value: 'template-editor' },
  { label: '业务操作员', value: 'business-user' },
  { label: '只读访客', value: 'guest' },
];

const previewPolicyOptions = [
  { label: '预览校验：兼容', value: 'compatible' },
  { label: '预览校验：严格', value: 'strict' },
];

const renameOptions = computed(() => {
  const result: Array<{ value: string; label: string }> = [];
  for (const f of catalog.value?.fields ?? []) {
    result.push({ value: f.fieldKey, label: `${f.label}（${f.fieldKey}）` });
    for (const c of f.children ?? []) {
      result.push({ value: c.fieldKey, label: `${f.label} / ${c.label}（${c.fieldKey}）` });
    }
  }

  return result;
});

function testIdProps(id: string): Record<string, string> {
  return { 'data-testid': id };
}

function showError(message: string): void {
  errorMessage.value = message;
}

function showInfo(message: string): void {
  infoMessage.value = message;
}

function clearError(): void {
  errorMessage.value = '';
}

async function loadCatalog(): Promise<void> {
  const seq = catalogSequencer.next();
  const roleAtStart = role.value;
  const catalogAtStart = catalogKey.value;
  if (!canEdit.value) {
    catalog.value = null;
    return;
  }

  try {
    const [loaded, policy] = await Promise.all([getCatalog(catalogAtStart), getHostBindingPolicy()]);
    if (!catalogSequencer.isLatest(seq) || role.value !== roleAtStart || catalogKey.value !== catalogAtStart || !canEdit.value) {
      return;
    }
    catalog.value = loaded;
    previewBindingMode.value = policy.designerPreviewMode;
    if (!renameOptions.value.some((o) => o.value === renameKey.value) && renameOptions.value[0]) {
      renameKey.value = renameOptions.value[0].value;
    }
  } catch (error) {
    if (catalogSequencer.isLatest(seq) && role.value === roleAtStart && catalogKey.value === catalogAtStart && canEdit.value) {
      showError(error instanceof ApiError ? error.display : String(error));
    }
  }
}

async function onChangePreviewPolicy(mode: BindingMode): Promise<void> {
  if (role.value !== 'admin') {
    return;
  }

  try {
    const updated = await updateHostBindingPolicy(mode);
    previewBindingMode.value = updated.designerPreviewMode;
    showInfo(`服务端设计预览策略已切换为${updated.designerPreviewMode === 'strict' ? '严格模式' : '兼容模式'}（正式出件始终强制严格模式）`);
  } catch (error) {
    showError(error instanceof ApiError ? error.display : String(error));
  }
}

async function applyRename(): Promise<void> {
  if (!renameLabel.value.trim() || !canEdit.value) {
    return;
  }

  const seq = catalogSequencer.next();
  const roleAtStart = role.value;
  const catalogAtStart = catalogKey.value;
  try {
    const updated = await renameCatalogField(renameKey.value, renameLabel.value.trim(), catalogAtStart);
    if (!catalogSequencer.isLatest(seq) || role.value !== roleAtStart || catalogKey.value !== catalogAtStart || !canEdit.value) {
      return;
    }
    catalog.value = updated;
    showInfo(`已将“${renameKey.value}”的显示名称改为“${renameLabel.value.trim()}”`);
  } catch (error) {
    if (catalogSequencer.isLatest(seq) && role.value === roleAtStart) {
      showError(error instanceof ApiError ? error.display : String(error));
    }
  }
}

function onChangeCatalog(next: DemoCatalogKey): void {
  if (catalogKey.value !== next) {
    catalogKey.value = next;
  }
}

watch(
  role,
  (next) => {
    setCurrentRole(next);
    catalogSequencer.next();
    catalog.value = null;
    clearError();
    void loadCatalog();
  },
  { flush: 'sync' },
);

watch(
  catalogKey,
  () => {
    catalogSequencer.next();
    catalog.value = null;
    void loadCatalog();
  },
  { flush: 'sync' },
);

onMounted(() => void loadCatalog());
</script>

<template>
  <NConfigProvider :theme-overrides="tenonThemeOverrides" :locale="zhCN" :date-locale="dateZhCN" class="config-root">
    <NMessageProvider>
      <div class="app-shell">
        <header class="app-header">
          <div class="app-header__left">
            <div class="brand">
              <img src="/icon-128.png" alt="TenonReport" class="brand__logo" />
              <span class="brand__name">TenonReport</span>
            </div>

            <nav class="app-nav" aria-label="主功能切换">
              <button
                type="button"
                class="nav-pill"
                :class="{ active: view === 'designer' }"
                data-testid="nav-designer"
                @click="view = 'designer'"
              >
                <NIcon :component="ColorPaletteOutline" :size="15" />
                模板设计
              </button>
              <button
                type="button"
                class="nav-pill"
                :class="{ active: view === 'order' }"
                data-testid="nav-order"
                @click="view = 'order'"
              >
                <NIcon :component="ReceiptOutline" :size="15" />
                采购订单
              </button>
              <button
                type="button"
                class="nav-pill"
                :class="{ active: view === 'inspection' }"
                data-testid="nav-inspection"
                @click="view = 'inspection'"
              >
                <NIcon :component="ClipboardOutline" :size="15" />
                巡检报告
              </button>
            </nav>
          </div>

          <div class="app-header__right">
            <div v-if="canEdit && view === 'designer'" class="header-control">
              <NIcon :component="FolderOutline" :size="14" color="#64748B" />
              <NSelect
                v-model:value="catalogKey"
                size="small"
                class="header-select-catalog"
                data-testid="host-catalog-select"
                :data-value="catalogKey"
                :options="catalogOptions"
              />
            </div>

            <div v-if="role === 'admin' && view === 'designer'" class="header-control">
              <NSelect
                size="small"
                class="header-select-catalog"
                data-testid="host-preview-policy-select"
                :data-value="previewBindingMode"
                :value="previewBindingMode"
                :options="previewPolicyOptions"
                @update:value="(v: BindingMode) => onChangePreviewPolicy(v)"
              />
            </div>

            <div class="header-control">
              <NIcon :component="PersonOutline" :size="14" color="#64748B" />
              <NSelect
                v-model:value="role"
                size="small"
                class="header-select-role"
                data-testid="host-role-select"
                :data-value="role"
                :options="roleOptions"
              />
            </div>

            <NPopover v-if="catalog && view === 'designer'" trigger="click" placement="bottom-end" :width="280">
              <template #trigger>
                <NButton size="small" quaternary data-testid="rename-field-trigger">
                  <template #icon><NIcon :component="SettingsOutline" /></template>
                  字段别名
                </NButton>
              </template>
              <div class="rename-popover">
                <div class="rename-popover__title">修改字段显示名称</div>
                <p class="rename-popover__desc">仅更新字段在设计器中的展示名称，已绑定的模板不受影响。</p>
                <NSelect
                  v-model:value="renameKey"
                  size="small"
                  data-testid="rename-field-key"
                  :data-value="renameKey"
                  :options="renameOptions"
                />
                <NInput
                  v-model:value="renameLabel"
                  size="small"
                  placeholder="输入新的显示名称"
                  :input-props="testIdProps('rename-field-label')"
                />
                <NButton size="small" type="primary" block data-testid="rename-field-apply" @click="applyRename">
                  确认修改
                </NButton>
              </div>
            </NPopover>
          </div>
        </header>

        <div v-if="errorMessage || infoMessage" class="app-banners">
          <NAlert
            v-if="errorMessage"
            type="error"
            closable
            :bordered="false"
            data-testid="host-error"
            @close="errorMessage = ''"
          >
            {{ errorMessage }}
          </NAlert>
          <NAlert
            v-if="infoMessage"
            type="success"
            closable
            :bordered="false"
            data-testid="host-info"
            @close="infoMessage = ''"
          >
            {{ infoMessage }}
          </NAlert>
        </div>

        <div class="app-main">
          <DesignerView
            v-show="view === 'designer'"
            :catalog="catalog"
            :catalog-key="catalogKey"
            :can-edit="canEdit"
            :preview-binding-mode="previewBindingMode"
            @change-catalog="onChangeCatalog"
            @error="showError"
            @info="showInfo"
            @clear="clearError"
          />
          <OrderView
            v-show="view === 'order'"
            :active="view === 'order'"
            :role="role"
            @error="showError"
            @info="showInfo"
            @clear="clearError"
          />
          <InspectionView
            v-show="view === 'inspection'"
            :active="view === 'inspection'"
            :role="role"
            @error="showError"
            @info="showInfo"
            @clear="clearError"
          />
        </div>
      </div>
    </NMessageProvider>
  </NConfigProvider>
</template>

<style scoped>
.config-root {
  height: 100%;
  width: 100%;
}
.app-shell {
  display: flex;
  flex-direction: column;
  height: 100vh;
  width: 100%;
  overflow: hidden;
  background: #f3f5f8;
}
.app-header {
  display: flex;
  gap: 16px;
  align-items: center;
  justify-content: space-between;
  height: 52px;
  padding: 0 16px;
  border-bottom: 1px solid #e2e8f0;
  background: #fff;
  flex-shrink: 0;
}
.app-header__left,
.app-header__right {
  display: flex;
  gap: 12px;
  align-items: center;
  min-width: 0;
}
.brand {
  display: flex;
  gap: 8px;
  align-items: center;
  padding-right: 12px;
  border-right: 1px solid #e2e8f0;
}
.brand__logo {
  width: 28px;
  height: 28px;
  border-radius: 6px;
  object-fit: contain;
  display: block;
}
.brand__name {
  font-size: 15px;
  font-weight: 700;
  letter-spacing: -0.02em;
  color: #0f172a;
}
.app-nav {
  display: inline-flex;
  gap: 4px;
  padding: 3px;
  border-radius: 8px;
  background: #f1f5f9;
}
.nav-pill {
  display: inline-flex;
  gap: 6px;
  align-items: center;
  padding: 5px 12px;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: #475569;
  font-size: 13px;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.15s ease;
}
.nav-pill:hover {
  color: #0f172a;
}
.nav-pill.active {
  background: #fff;
  color: #2563eb;
  font-weight: 600;
  box-shadow: 0 1px 3px rgb(15 23 42 / 8%);
}
.header-control {
  display: flex;
  gap: 6px;
  align-items: center;
}
.header-select-catalog {
  width: 156px;
}
.header-select-role {
  width: 184px;
}
.rename-popover {
  display: grid;
  gap: 8px;
}
.rename-popover__title {
  font-size: 13px;
  font-weight: 600;
  color: #0f172a;
}
.rename-popover__desc {
  margin: 0;
  font-size: 12px;
  color: #64748b;
}
.app-banners {
  display: grid;
  flex-shrink: 0;
  border-bottom: 1px solid #e2e8f0;
}
.app-main {
  flex: 1;
  min-height: 0;
  overflow: hidden;
}
</style>

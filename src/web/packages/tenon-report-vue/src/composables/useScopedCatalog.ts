import { computed, type Ref } from 'vue';
import { findBlockLocation, resolveScopedCatalogFields } from '../templateOps';
import type {
  DataCatalog,
  FieldDescriptor,
  GroupBlock,
  RenderDiagnostic,
  ReportBlock,
  ReportTemplate,
  TableBlock,
} from '../types';

/** 文档结构树的扁平展示项（含分组内嵌套子区块，按缩进层级展示）。 */
export interface FlatTreeBlock {
  block: ReportBlock;
  depth: number;
  index: number;
  siblingCount: number;
}

function flattenBlocks(blocks: ReportBlock[], depth = 0): FlatTreeBlock[] {
  const result: FlatTreeBlock[] = [];
  blocks.forEach((block, index) => {
    result.push({ block, depth, index, siblingCount: blocks.length });
    if (block.kind === 'group') {
      result.push(...flattenBlocks(block.children, depth + 1));
    }
  });
  return result;
}

/**
 * 封装设计器中基于当前选中路径与词法分组作用域的字段目录、结构树与诊断索引派生状态。
 */
export function useScopedCatalog(options: {
  getTemplate: () => ReportTemplate;
  getCatalog: () => DataCatalog;
  getDiagnostics: () => RenderDiagnostic[];
  selectedBlockId: Ref<string | null>;
  fieldSearch: Ref<string>;
}) {
  const selectedLocation = computed(
    () => findBlockLocation(options.getTemplate().blocks, options.selectedBlockId.value) ?? null,
  );
  const selectedBlock = computed(() => selectedLocation.value?.block ?? null);

  const scalarFields = computed(() => options.getCatalog().fields.filter((f) => f.dataType !== 'collection'));
  const collectionFields = computed(() => options.getCatalog().fields.filter((f) => f.dataType === 'collection'));

  const filteredScalarFields = computed(() => {
    const q = options.fieldSearch.value.trim().toLowerCase();
    if (!q) {
      return scalarFields.value;
    }
    return scalarFields.value.filter(
      (f) => f.label.toLowerCase().includes(q) || f.fieldKey.toLowerCase().includes(q),
    );
  });

  const filteredCollectionFields = computed(() => {
    const q = options.fieldSearch.value.trim().toLowerCase();
    if (!q) {
      return collectionFields.value;
    }
    return collectionFields.value.filter(
      (f) =>
        f.label.toLowerCase().includes(q) ||
        f.fieldKey.toLowerCase().includes(q) ||
        (f.children ?? []).some((c) => c.label.toLowerCase().includes(q) || c.fieldKey.toLowerCase().includes(q)),
    );
  });

  /** 当前选中区块所在词法作用域对应的候选字段（分组内优先展示本分组字段 + 外层标量）。 */
  const scopedCatalogFields = computed<FieldDescriptor[]>(() => {
    const ancestors = selectedLocation.value?.ancestorGroups ?? [];
    return resolveScopedCatalogFields(options.getCatalog(), ancestors);
  });
  const scopedScalarFields = computed<FieldDescriptor[]>(() => {
    const local = scopedCatalogFields.value.filter((f) => f.dataType !== 'collection');
    const seen = new Set(local.map((f) => f.fieldKey));
    return [...local, ...scalarFields.value.filter((f) => !seen.has(f.fieldKey))];
  });
  const scopedCollectionFields = computed<FieldDescriptor[]>(() =>
    scopedCatalogFields.value.filter((f) => f.dataType === 'collection'),
  );

  function datasetChildren(table: TableBlock): FieldDescriptor[] {
    const loc = findBlockLocation(options.getTemplate().blocks, table.blockId);
    const scopeFields = resolveScopedCatalogFields(options.getCatalog(), loc?.ancestorGroups ?? []);
    return scopeFields.find((f) => f.fieldKey === table.datasetKey)?.children ?? [];
  }

  function groupChildrenFields(group: GroupBlock): FieldDescriptor[] {
    const loc = findBlockLocation(options.getTemplate().blocks, group.blockId);
    const scopeFields = resolveScopedCatalogFields(options.getCatalog(), loc?.ancestorGroups ?? []);
    return scopeFields.find((f) => f.fieldKey === group.datasetKey)?.children ?? [];
  }

  const flatTreeBlocks = computed(() => flattenBlocks(options.getTemplate().blocks));

  const errorBlockIds = computed(
    () => new Set(options.getDiagnostics().filter((d) => d.severity === 'error' && d.blockId).map((d) => d.blockId as string)),
  );
  const errorColumnKeys = computed(
    () =>
      new Set(
        options
          .getDiagnostics()
          .filter((d) => d.severity === 'error' && d.blockId && d.columnId)
          .map((d) => `${d.blockId}:${d.columnId}`),
      ),
  );
  const warningBlockIds = computed(
    () => new Set(options.getDiagnostics().filter((d) => d.severity === 'warning' && d.blockId).map((d) => d.blockId as string)),
  );
  const warningColumnKeys = computed(
    () =>
      new Set(
        options
          .getDiagnostics()
          .filter((d) => d.severity === 'warning' && d.blockId && d.columnId)
          .map((d) => `${d.blockId}:${d.columnId}`),
      ),
  );
  const warningCount = computed(() => options.getDiagnostics().filter((d) => d.severity === 'warning').length);
  const errorCount = computed(() => options.getDiagnostics().filter((d) => d.severity === 'error').length);

  return {
    selectedLocation,
    selectedBlock,
    scalarFields,
    collectionFields,
    filteredScalarFields,
    filteredCollectionFields,
    scopedCatalogFields,
    scopedScalarFields,
    scopedCollectionFields,
    datasetChildren,
    groupChildrenFields,
    flatTreeBlocks,
    errorBlockIds,
    warningBlockIds,
    errorColumnKeys,
    warningColumnKeys,
    warningCount,
    errorCount,
  };
}

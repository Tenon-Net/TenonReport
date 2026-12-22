import { ref, toRaw, watch } from 'vue';
import { HistoryManager } from '../history';
import { findBlock } from '../templateOps';
import type { ReportBlock, ReportTemplate } from '../types';

/**
 * 封装设计器的模板撤销/重做栈、外部 `v-model:template` 引用同步及按 `blockId` 修订辅助。
 */
export function useTemplateHistory(options: {
  getTemplate: () => ReportTemplate;
  isReadonly: () => boolean;
  onEmit: (next: ReportTemplate) => void;
  onAfterChange: () => void;
  onExternalReset: () => void;
}) {
  const history = new HistoryManager<ReportTemplate>(options.getTemplate());
  const canUndo = ref(false);
  const canRedo = ref(false);
  let lastEmitted: ReportTemplate | null = null;

  function syncFlags(): void {
    canUndo.value = history.canUndo;
    canRedo.value = history.canRedo;
  }

  watch(options.getTemplate, (next) => {
    // 忽略由本组件自身发出并回流的同一对象引用，保留撤销/重做栈
    if (toRaw(next) === lastEmitted) {
      options.onAfterChange();
      return;
    }

    history.reset(next);
    options.onExternalReset();
    syncFlags();
    options.onAfterChange();
  });

  function apply(next: ReportTemplate, coalesceKey?: string): void {
    if (options.isReadonly()) {
      return;
    }

    history.push(next, coalesceKey);
    lastEmitted = next;
    options.onEmit(next);
    syncFlags();
  }

  function commit(mutator: (draft: ReportTemplate) => void, coalesceKey?: string): void {
    const draft = history.current;
    mutator(draft);
    apply(draft, coalesceKey);
  }

  function editBlock<K extends ReportBlock['kind']>(
    blockId: string | undefined,
    kind: K,
    fn: (block: Extract<ReportBlock, { kind: K }>) => void,
    coalesceKey?: string,
  ): void {
    if (!blockId) {
      return;
    }

    commit(
      (draft) => {
        const block = findBlock(draft, blockId);
        if (block && block.kind === kind) {
          fn(block as Extract<ReportBlock, { kind: K }>);
        }
      },
      coalesceKey ? `${blockId}:${coalesceKey}` : undefined,
    );
  }

  function undo(): void {
    const previous = history.undo();
    if (previous) {
      lastEmitted = previous;
      options.onEmit(previous);
      syncFlags();
      options.onAfterChange();
    }
  }

  function redo(): void {
    const next = history.redo();
    if (next) {
      lastEmitted = next;
      options.onEmit(next);
      syncFlags();
      options.onAfterChange();
    }
  }

  return {
    history,
    canUndo,
    canRedo,
    apply,
    commit,
    editBlock,
    undo,
    redo,
  };
}

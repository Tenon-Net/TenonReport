/**
 * 通用撤销/重做管理器。所有快照通过 JSON 深拷贝隔离引用（兼容 Vue 响应式代理）。
 * 连续的同类编辑（相同 coalesceKey 且间隔很短）合并为一个撤销步骤，避免每个按键一个步骤。
 */
export function cloneDeep<T>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T;
}

export class HistoryManager<T> {
  private past: T[] = [];
  private future: T[] = [];
  private present: T;
  private lastKey: string | undefined;
  private lastAt = 0;

  constructor(
    initial: T,
    private readonly coalesceWindowMs = 800,
  ) {
    this.present = cloneDeep(initial);
  }

  get current(): T {
    return cloneDeep(this.present);
  }

  get canUndo(): boolean {
    return this.past.length > 0;
  }

  get canRedo(): boolean {
    return this.future.length > 0;
  }

  push(next: T, coalesceKey?: string, now: number = Date.now()): void {
    const coalesce =
      coalesceKey !== undefined &&
      coalesceKey === this.lastKey &&
      now - this.lastAt <= this.coalesceWindowMs &&
      this.past.length > 0;

    if (!coalesce) {
      this.past.push(this.present);
    }

    this.present = cloneDeep(next);
    this.future = [];
    this.lastKey = coalesceKey;
    this.lastAt = now;
  }

  undo(): T | undefined {
    const previous = this.past.pop();
    if (previous === undefined) {
      return undefined;
    }

    this.future.push(this.present);
    this.present = previous;
    this.lastKey = undefined;
    return this.current;
  }

  redo(): T | undefined {
    const next = this.future.pop();
    if (next === undefined) {
      return undefined;
    }

    this.past.push(this.present);
    this.present = next;
    this.lastKey = undefined;
    return this.current;
  }

  reset(initial: T): void {
    this.past = [];
    this.future = [];
    this.present = cloneDeep(initial);
    this.lastKey = undefined;
  }
}

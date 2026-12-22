/**
 * 通过 JSON 序列化执行深拷贝以隔离引用（兼容 Vue 响应式代理）。
 */
export function cloneDeep<T>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T;
}

/**
 * 通用撤销/重做管理器。所有快照通过 JSON 深拷贝隔离引用（兼容 Vue 响应式代理）。
 * 连续的同类编辑（相同 coalesceKey 且间隔不超过合并窗口）合并为一个撤销步骤，避免每个按键生成一个步骤。
 */
export class HistoryManager<T> {
  private past: T[] = [];
  private future: T[] = [];
  private present: T;
  private lastKey: string | undefined;
  private lastAt = 0;

  /**
   * @param initial 初始状态快照。
   * @param coalesceWindowMs 相同 `coalesceKey` 编辑合并的时间窗口（毫秒），默认 800 ms。
   * @param maxHistory 最多保留的撤销历史步数，默认 100 步。
   */
  constructor(
    initial: T,
    private readonly coalesceWindowMs = 800,
    private readonly maxHistory = 100,
  ) {
    this.present = cloneDeep(initial);
  }

  /** 返回当前状态快照的深拷贝。 */
  get current(): T {
    return cloneDeep(this.present);
  }

  /** 是否存在可撤销的历史步骤。 */
  get canUndo(): boolean {
    return this.past.length > 0;
  }

  /** 是否存在可重做的历史步骤。 */
  get canRedo(): boolean {
    return this.future.length > 0;
  }

  /**
   * 推入新状态并清空重做分支。
   * @param next 新状态对象。
   * @param coalesceKey 可选合并键；窗口内连续同键编辑将折叠为单一步骤。
   * @param now 当前时间戳（毫秒），默认 `Date.now()`。
   */
  push(next: T, coalesceKey?: string, now: number = Date.now()): void {
    const coalesce =
      coalesceKey !== undefined &&
      coalesceKey === this.lastKey &&
      now - this.lastAt <= this.coalesceWindowMs &&
      this.past.length > 0;

    if (!coalesce) {
      this.past.push(this.present);
      if (this.maxHistory > 0 && this.past.length > this.maxHistory) {
        this.past.shift();
      }
    }

    this.present = cloneDeep(next);
    this.future = [];
    this.lastKey = coalesceKey;
    this.lastAt = now;
  }

  /** 撤销一步并返回恢复后的状态快照；无可撤销步骤时返回 `undefined`。 */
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

  /** 重做一步并返回恢复后的状态快照；无可重做步骤时返回 `undefined`。 */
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

  /** 清空撤销/重做栈并以新的初始快照重置管理器。 */
  reset(initial: T): void {
    this.past = [];
    this.future = [];
    this.present = cloneDeep(initial);
    this.lastKey = undefined;
  }
}

/**
 * 单调请求序号：每次发起请求先取号，响应返回时只有仍是最新号的结果才允许应用，
 * 晚到的旧响应直接丢弃（取消请求只能节省资源，不能代替这个判断）。
 */
export interface RequestSequencer {
  /** 递增并返回最新请求序号。 */
  next(): number;
  /** 判断指定序号是否仍为最新一次发出的请求。 */
  isLatest(seq: number): boolean;
}

/** 创建用于防止异步竞态覆盖的单调请求序号器。 */
export function createRequestSequencer(): RequestSequencer {
  let latest = 0;
  return {
    next() {
      latest += 1;
      return latest;
    },
    isLatest(seq: number) {
      return seq === latest;
    },
  };
}

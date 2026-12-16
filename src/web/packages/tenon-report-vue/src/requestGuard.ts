/**
 * 单调请求序号：每次发起请求先取号，响应返回时只有仍是最新号的结果才允许应用，
 * 晚到的旧响应直接丢弃（取消请求只能节省资源，不能代替这个判断）。
 */
export interface RequestSequencer {
  next(): number;
  isLatest(seq: number): boolean;
}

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

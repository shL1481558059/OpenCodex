import { afterEach, describe, expect, it, vi } from "vitest";
import { effectScope, type EffectScope } from "vue";
import { createDefaultLogFilters } from "../state/logFilters";

const listLogsMock = vi.fn();
const getLogStatsMock = vi.fn();

vi.mock("../api/logs", () => ({
  listLogs: (...args: unknown[]) => listLogsMock(...args),
  getLogStats: (...args: unknown[]) => getLogStatsMock(...args)
}));

import { useLogsData } from "./useLogsData";

const filters = createDefaultLogFilters(Date.UTC(2026, 0, 2, 3, 4, 5));

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

let scope: EffectScope | null = null;

afterEach(() => {
  scope?.stop();
  scope = null;
  vi.clearAllMocks();
});

describe("useLogsData 取消与代次守卫", () => {
  it("旧筛选响应晚到时不会覆盖新筛选结果", async () => {
    const firstList = deferred<{ events: unknown[]; total: number }>();
    const secondList = deferred<{ events: unknown[]; total: number }>();
    const stats = { data: { currency_rate: 7.25, summary: {} } };
    getLogStatsMock.mockResolvedValue(stats.data);
    listLogsMock.mockReturnValueOnce(firstList.promise).mockReturnValueOnce(secondList.promise);

    let data!: ReturnType<typeof useLogsData>;
    scope = effectScope();
    scope.run(() => {
      data = useLogsData();
    });

    const firstLoad = data.loadLogs({ ...filters, model: "old" }, 1, 20);
    const secondLoad = data.loadLogs({ ...filters, model: "new" }, 1, 20);

    secondList.resolve({ events: [{ id: "new" }], total: 1 });
    expect(await secondLoad).toBe(true);
    firstList.resolve({ events: [{ id: "old" }], total: 99 });
    // 旧代次的加载被判定为"已被替代"，且不写入旧结果
    expect(await firstLoad).toBe(true);
    expect(data.logs.value).toEqual([{ id: "new" }]);
    expect(data.total.value).toBe(1);
  });

  it("新请求会取消上一请求的 AbortSignal", async () => {
    const signals: AbortSignal[] = [];
    listLogsMock.mockImplementation((_params: unknown, signal: AbortSignal) => {
      signals.push(signal);
      return Promise.resolve({ events: [], total: 0 });
    });
    getLogStatsMock.mockResolvedValue({ currency_rate: 7.25, summary: {} });

    let data!: ReturnType<typeof useLogsData>;
    scope = effectScope();
    scope.run(() => {
      data = useLogsData();
    });

    await data.loadLogs(filters, 1, 20);
    await data.loadLogs(filters, 2, 20);

    expect(signals.length).toBe(2);
    expect(signals[0].aborted).toBe(true);
    expect(signals[1].aborted).toBe(false);
  });

  it("请求失败返回 false、提示错误且不清空已有数据（供上层回滚）", async () => {
    const onError = vi.fn();
    let data!: ReturnType<typeof useLogsData>;
    scope = effectScope();
    scope.run(() => {
      data = useLogsData({ onError });
    });

    listLogsMock.mockResolvedValueOnce({ events: [{ id: "keep" }], total: 1 });
    expect(await data.loadLogs(filters, 1, 20)).toBe(true);
    listLogsMock.mockRejectedValueOnce(new Error("boom"));
    expect(await data.loadLogs(filters, 2, 20)).toBe(false);
    expect(onError).toHaveBeenCalledWith("boom");
    expect(data.logs.value).toEqual([{ id: "keep" }]);
    expect(data.total.value).toBe(1);
  });

  it("refresh 并发加载列表与统计，任一失败返回 false", async () => {
    listLogsMock.mockResolvedValue({ events: [], total: 0 });
    getLogStatsMock.mockRejectedValueOnce(new Error("stats down"));
    const onError = vi.fn();
    let data!: ReturnType<typeof useLogsData>;
    scope = effectScope();
    scope.run(() => {
      data = useLogsData({ onError });
    });

    expect(await data.refresh(filters, 1, 20)).toBe(false);
    expect(onError).toHaveBeenCalledWith("stats down");
    expect(listLogsMock).toHaveBeenCalledTimes(1);
    expect(getLogStatsMock).toHaveBeenCalledTimes(1);
  });

  it("refresh 中统计失败时列表也保持旧快照（原子提交）", async () => {
    listLogsMock.mockResolvedValueOnce({ events: [{ id: "old-a" }], total: 1 });
    getLogStatsMock.mockResolvedValueOnce({ currency_rate: 7.1, summary: { request_count: 1 } });
    const onError = vi.fn();
    let data!: ReturnType<typeof useLogsData>;
    scope = effectScope();
    scope.run(() => {
      data = useLogsData({ onError });
    });

    expect(await data.refresh(filters, 1, 20)).toBe(true);

    // 切换到 B：列表成功但统计 503，不能只提交列表。
    listLogsMock.mockResolvedValueOnce({ events: [{ id: "new-b" }], total: 9 });
    getLogStatsMock.mockRejectedValueOnce(new Error("stats 503"));

    expect(await data.refresh({ ...filters, model: "b" }, 1, 20)).toBe(false);
    expect(onError).toHaveBeenCalledWith("stats 503");
    expect(data.logs.value).toEqual([{ id: "old-a" }]);
    expect(data.total.value).toBe(1);
    expect(data.summary.value.request_count).toBe(1);
    expect(data.currencyRate.value).toBe(7.1);
  });

  it("refresh 成功时同时提交列表与统计", async () => {
    listLogsMock.mockResolvedValueOnce({ events: [{ id: "a" }], total: 1 });
    getLogStatsMock.mockResolvedValueOnce({ currency_rate: 7.0, summary: { request_count: 1 } });
    let data!: ReturnType<typeof useLogsData>;
    scope = effectScope();
    scope.run(() => {
      data = useLogsData();
    });
    expect(await data.refresh(filters, 1, 20)).toBe(true);

    listLogsMock.mockResolvedValueOnce({ events: [{ id: "b" }], total: 2 });
    getLogStatsMock.mockResolvedValueOnce({ currency_rate: 7.2, summary: { request_count: 2 } });
    expect(await data.refresh({ ...filters, model: "b" }, 1, 20)).toBe(true);

    expect(data.logs.value).toEqual([{ id: "b" }]);
    expect(data.total.value).toBe(2);
    expect(data.summary.value.request_count).toBe(2);
    expect(data.currencyRate.value).toBe(7.2);
  });

  it("统计成功时写入汇率与汇总", async () => {
    listLogsMock.mockResolvedValue({ events: [], total: 0 });
    getLogStatsMock.mockResolvedValue({
      currency_rate: 7.1,
      summary: { request_count: 12, total_tokens: 34 }
    });
    let data!: ReturnType<typeof useLogsData>;
    scope = effectScope();
    scope.run(() => {
      data = useLogsData();
    });

    expect(await data.loadStats(filters)).toBe(true);
    expect(data.currencyRate.value).toBe(7.1);
    expect(data.summary.value.request_count).toBe(12);
    expect(data.summary.value.total_tokens).toBe(34);
    expect(data.hasLoadedStats.value).toBe(true);
  });
});

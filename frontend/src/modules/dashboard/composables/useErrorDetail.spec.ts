import { describe, expect, it, vi } from "vitest";
import { effectScope } from "vue";

const getErrorLogDetailMock = vi.fn();

vi.mock("../api/errorDetail", () => ({
  getErrorLogDetail: (...args: unknown[]) => getErrorLogDetailMock(...args),
}));

import { useErrorDetail } from "./useErrorDetail";
import type { LogDetailResponse } from "../types";

function runScoped() {
  const scope = effectScope();
  const result = scope.run(() => useErrorDetail());
  if (!result) throw new Error("组合式未返回结果");
  return { result, scope };
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

async function flush(): Promise<void> {
  await Promise.resolve();
  await Promise.resolve();
  await Promise.resolve();
}

describe("useErrorDetail", () => {
  it("连续打开不同错误时取消上一次请求，并丢弃过期响应", async () => {
    getErrorLogDetailMock.mockReset();
    const first = deferred<LogDetailResponse>();
    const second = deferred<LogDetailResponse>();
    let firstSignal: AbortSignal | undefined;
    let secondSignal: AbortSignal | undefined;
    getErrorLogDetailMock
      .mockImplementationOnce((_id: string, signal?: AbortSignal) => {
        firstSignal = signal;
        return first.promise;
      })
      .mockImplementationOnce((_id: string, signal?: AbortSignal) => {
        secondSignal = signal;
        return second.promise;
      });

    const { result, scope } = runScoped();
    void result.open("log-1");
    expect(result.visible.value).toBe(true);
    expect(result.loading.value).toBe(true);

    void result.open("log-2");
    expect(firstSignal?.aborted).toBe(true);
    expect(secondSignal?.aborted).toBe(false);

    // 过期响应即使到达也不会覆盖当前详情。
    first.resolve({ request_id: "old" });
    await flush();
    expect(result.detail.value).toBeNull();
    expect(result.loading.value).toBe(true);

    second.resolve({ request_id: "new" });
    await flush();
    expect(result.detail.value?.request_id).toBe("new");
    expect(result.loading.value).toBe(false);
    scope.stop();
  });

  it("reset 中止进行中的请求并清空弹窗状态", () => {
    getErrorLogDetailMock.mockReset();
    const pending = deferred<LogDetailResponse>();
    let signal: AbortSignal | undefined;
    getErrorLogDetailMock.mockImplementationOnce((_id: string, next?: AbortSignal) => {
      signal = next;
      return pending.promise;
    });

    const { result, scope } = runScoped();
    void result.open("log-1");
    expect(signal?.aborted).toBe(false);
    result.reset();
    expect(signal?.aborted).toBe(true);
    expect(result.visible.value).toBe(false);
    expect(result.loading.value).toBe(false);
    expect(result.error.value).toBe("");
    expect(result.detail.value).toBeNull();
    scope.stop();
  });

  it("空 id 不发起请求", () => {
    getErrorLogDetailMock.mockReset();
    const { result, scope } = runScoped();
    void result.open("");
    expect(getErrorLogDetailMock).not.toHaveBeenCalled();
    scope.stop();
  });
});

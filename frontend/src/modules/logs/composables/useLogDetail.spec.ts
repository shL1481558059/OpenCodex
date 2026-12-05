import { afterEach, describe, expect, it, vi } from "vitest";
import { effectScope, type EffectScope } from "vue";

const getLogDetailMock = vi.fn();

vi.mock("../api/logs", () => ({
  getLogDetail: (...args: unknown[]) => getLogDetailMock(...args)
}));

import { useLogDetail } from "./useLogDetail";

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res) => {
    resolve = res;
  });
  return { promise, resolve };
}

let scope: EffectScope | null = null;

afterEach(() => {
  scope?.stop();
  scope = null;
  vi.clearAllMocks();
});

describe("useLogDetail 取消与代次守卫", () => {
  it("连续打开两条日志时，旧响应不会覆盖新详情", async () => {
    const first = deferred<{ id: string }>();
    const second = deferred<{ id: string }>();
    getLogDetailMock.mockReturnValueOnce(first.promise).mockReturnValueOnce(second.promise);

    let detail!: ReturnType<typeof useLogDetail>;
    scope = effectScope();
    scope.run(() => {
      detail = useLogDetail();
    });

    const firstOpen = detail.open({ id: "log-1" });
    const secondOpen = detail.open({ id: "log-2" });
    second.resolve({ id: "log-2" });
    await secondOpen;
    expect(detail.selected.value).toEqual({ id: "log-2" });
    expect(detail.loading.value).toBe(false);

    first.resolve({ id: "log-1" });
    await firstOpen;
    expect(detail.selected.value).toEqual({ id: "log-2" });
  });

  it("关闭/重置会取消在途请求并清空状态", async () => {
    const pending = deferred<{ id: string }>();
    const signals: AbortSignal[] = [];
    getLogDetailMock.mockImplementation((_id: unknown, signal: AbortSignal) => {
      signals.push(signal);
      return pending.promise;
    });

    let detail!: ReturnType<typeof useLogDetail>;
    scope = effectScope();
    scope.run(() => {
      detail = useLogDetail();
    });

    const open = detail.open({ id: "log-1" });
    detail.reset();
    expect(signals[0].aborted).toBe(true);
    pending.resolve({ id: "log-1" });
    await open;
    expect(detail.selected.value).toBeNull();
    expect(detail.loading.value).toBe(false);
    expect(detail.visible.value).toBe(true);
    detail.close();
    expect(detail.visible.value).toBe(false);
  });

  it("缺少详情 ID 时展示错误信息而不发请求", async () => {
    let detail!: ReturnType<typeof useLogDetail>;
    scope = effectScope();
    scope.run(() => {
      detail = useLogDetail();
    });
    await detail.open({ id: null });
    expect(getLogDetailMock).not.toHaveBeenCalled();
    expect(detail.error.value).toContain("日志缺少详情 ID");
    expect(detail.loading.value).toBe(false);
  });
});

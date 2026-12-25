import { afterEach, describe, expect, it, vi } from "vitest";
import { effectScope, type EffectScope } from "vue";

const getLogDetailMock = vi.fn();
const getLogDetailContentMock = vi.fn();

vi.mock("../api/logs", () => ({
  getLogDetail: (...args: unknown[]) => getLogDetailMock(...args),
  getLogDetailContent: (...args: unknown[]) => getLogDetailContentMock(...args),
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

async function waitForContent(detail: ReturnType<typeof useLogDetail>, type: string): Promise<void> {
  await vi.waitFor(() => {
    expect(detail.contentType.value).toBe(type);
    expect(detail.contentLoading.value).toBe(false);
  });
}

describe("useLogDetail 取消与代次守卫", () => {
  it("连续打开两条日志时，旧响应不会覆盖新详情", async () => {
    const first = deferred<{ id: string }>();
    const second = deferred<{ id: string }>();
    getLogDetailMock.mockReturnValueOnce(first.promise).mockReturnValueOnce(second.promise);
    getLogDetailContentMock.mockResolvedValue({ type: "request_headers", content: "{}" });

    let detail!: ReturnType<typeof useLogDetail>;
    scope = effectScope();
    scope.run(() => {
      detail = useLogDetail();
    });

    const firstOpen = detail.open({ id: "log-1" });
    const secondOpen = detail.open({ id: "log-2" });
    second.resolve({ id: "log-2" });
    await secondOpen;
    await waitForContent(detail, "request_headers");
    expect(detail.selected.value).toEqual({ id: "log-2" });
    expect(detail.loading.value).toBe(false);

    first.resolve({ id: "log-1" });
    await firstOpen;
    expect(detail.selected.value).toEqual({ id: "log-2" });
    expect(detail.content.value).toBe("{}");
  });

  it("先取元数据和默认 Tab，切换时才取其他内容并缓存成功结果", async () => {
    getLogDetailMock.mockResolvedValue({ id: "log-1", request_id: "req-1" });
    getLogDetailContentMock.mockImplementation(async (_id: string, type: string) => ({ type, content: `{"${type}":true}` }));

    let detail!: ReturnType<typeof useLogDetail>;
    scope = effectScope();
    scope.run(() => {
      detail = useLogDetail();
    });

    await detail.openById("log-1");
    await waitForContent(detail, "request_headers");
    expect(getLogDetailMock).toHaveBeenCalledTimes(1);
    expect(getLogDetailContentMock.mock.calls.map((call) => call[1])).toEqual(["request_headers"]);

    await detail.loadContent("request_body");
    expect(detail.content.value).toBe('{"request_body":true}');
    await detail.loadContent("request_body");
    expect(getLogDetailContentMock.mock.calls.map((call) => call[1])).toEqual(["request_headers", "request_body"]);
  });

  it("快速切 Tab 时取消旧请求且迟到响应不能覆盖当前内容", async () => {
    getLogDetailMock.mockResolvedValue({ id: "log-1" });
    const old = deferred<{ type: string; content: string }>();
    const current = deferred<{ type: string; content: string }>();
    const signals: AbortSignal[] = [];
    getLogDetailContentMock.mockImplementation((
      _id: string,
      type: string,
      signal: AbortSignal,
    ) => {
      signals.push(signal);
      if (type === "request_headers") return Promise.resolve({ type, content: "headers" });
      if (type === "request_body") return old.promise;
      return current.promise;
    });

    let detail!: ReturnType<typeof useLogDetail>;
    scope = effectScope();
    scope.run(() => {
      detail = useLogDetail();
    });
    await detail.openById("log-1");
    await waitForContent(detail, "request_headers");

    const oldLoad = detail.loadContent("request_body");
    const currentLoad = detail.loadContent("upstream_request_body");
    expect(signals[1].aborted).toBe(true);
    current.resolve({ type: "upstream_request_body", content: "current" });
    await currentLoad;
    old.resolve({ type: "request_body", content: "stale" });
    await oldLoad;

    expect(detail.activeContentType.value).toBe("upstream_request_body");
    expect(detail.contentType.value).toBe("upstream_request_body");
    expect(detail.content.value).toBe("current");
  });

  it("关闭/重置会取消在途请求并清空状态", async () => {
    const pending = deferred<{ id: string }>();
    const contentPending = deferred<{ type: string; content: string }>();
    const signals: AbortSignal[] = [];
    getLogDetailMock.mockImplementation((_id: unknown, signal: AbortSignal) => {
      signals.push(signal);
      return pending.promise;
    });
    getLogDetailContentMock.mockImplementation((_id: unknown, _type: unknown, signal: AbortSignal) => {
      signals.push(signal);
      return contentPending.promise;
    });

    let detail!: ReturnType<typeof useLogDetail>;
    scope = effectScope();
    scope.run(() => {
      detail = useLogDetail();
    });

    const open = detail.open({ id: "log-1" });
    pending.resolve({ id: "log-1" });
    await open;
    await vi.waitFor(() => expect(getLogDetailContentMock).toHaveBeenCalledOnce());
    detail.reset();
    expect(signals.some((signal) => signal.aborted)).toBe(true);
    contentPending.resolve({ type: "request_headers", content: "late" });
    await Promise.resolve();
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

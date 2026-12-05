import { describe, expect, it, vi } from "vitest";
import { effectScope, type EffectScope } from "vue";

const streamFactory = vi.fn();

vi.mock("@/shared/realtime/sseClient.js", () => ({
  createSseStream: (options: {
    path: string;
    events: Record<string, (payload: unknown) => void>;
    onStatus?: (status: string) => void;
  }) => {
    const handle = {
      start: vi.fn(),
      stop: vi.fn(),
      get status() {
        return "idle";
      },
      options,
    };
    streamFactory(options, handle);
    return handle;
  },
}));

import { useMonitorStream, useQueueStream } from "./useMonitorStream";

interface CreatedStream {
  path: string;
  events: Record<string, (payload: unknown) => void>;
  onStatus: (status: string) => void;
}

function lastStream(): { options: CreatedStream; handle: { stop: ReturnType<typeof vi.fn> } } {
  const call = streamFactory.mock.calls.at(-1);
  if (!call) throw new Error("SSE 客户端未被创建");
  return { options: call[0] as CreatedStream, handle: call[1] as { stop: ReturnType<typeof vi.fn> } };
}

function runScoped<T>(setup: () => T): { result: T; scope: EffectScope } {
  const scope = effectScope();
  const result = scope.run(setup);
  if (result === undefined) throw new Error("作用域内未返回组合式结果");
  return { result, scope };
}

describe("useMonitorStream", () => {
  it("启动/停止透传到统一 SSE 客户端，并在作用域销毁时自动 stop", () => {
    streamFactory.mockClear();
    const { result, scope } = runScoped(() => {
      const stream = useMonitorStream<string>({
        path: "/test/stream",
        event: "payload",
        parse: (payload) => [String(payload)],
        labels: { idle: "连接中", connecting: "连接中", live: "实时更新中", disconnected: "未连接" },
      });
      stream.start();
      return stream;
    });

    const { options, handle } = lastStream();
    expect(options.path).toBe("/test/stream");
    expect(handle.stop).not.toHaveBeenCalled();

    options.events.payload?.("hello");
    options.onStatus("live");
    expect(result.items.value).toEqual(["hello"]);
    expect(result.status.value).toBe("live");
    expect(result.connected.value).toBe(true);
    expect(result.loading.value).toBe(false);
    expect(result.statusText.value).toBe("实时更新中");

    scope.stop();
    expect(handle.stop).toHaveBeenCalledTimes(1);
  });

  it("useQueueStream 使用队列归一化与文案", () => {
    streamFactory.mockClear();
    const { result, scope } = runScoped(() => useQueueStream());
    const { options } = lastStream();
    expect(options.path).toBe("/monitor/active-channels/stream");

    options.onStatus("connecting");
    expect(result.statusText.value).toBe("连接中");
    expect(result.loading.value).toBe(true);

    options.events.queue?.({
      channels: [{ channel_id: "c1", channel_name: "渠道", processing_count: 2, models: [] }],
    });
    expect(result.items.value).toHaveLength(1);
    expect(result.items.value[0]?.channel_name).toBe("渠道");

    options.onStatus("disconnected");
    expect(result.statusText.value).toBe("未连接");
    expect(result.connected.value).toBe(false);
    scope.stop();
  });
});

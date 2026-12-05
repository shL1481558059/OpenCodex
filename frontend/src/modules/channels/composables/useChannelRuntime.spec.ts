import { describe, expect, it, vi } from "vitest";
import { useChannelRuntime, type ChannelRuntimeStreamFactory } from "./useChannelRuntime";

function createFakeFactory() {
  const streams: Array<{ starts: number; stops: number }> = [];
  const factory: ChannelRuntimeStreamFactory = (options) => {
    const record = { starts: 0, stops: 0 };
    streams.push(record);
    return {
      start: () => {
        record.starts += 1;
        options.onStatus?.("live");
      },
      stop: () => {
        record.stops += 1;
        options.onStatus?.("idle");
      }
    };
  };
  return { factory, streams };
}

describe("useChannelRuntime", () => {
  it("先等列表返回再启动 SSE", async () => {
    const { factory, streams } = createFakeFactory();
    let resolveList: (value: unknown) => void = () => {};
    const ready = new Promise((resolve) => {
      resolveList = resolve;
    });
    const runtime = useChannelRuntime({ onPayload: () => {}, streamFactory: factory });

    const starting = runtime.startAfter(ready);
    await Promise.resolve();
    expect(streams).toHaveLength(0);
    expect(runtime.loading.value).toBe(true);

    resolveList(undefined);
    await starting;
    expect(streams).toHaveLength(1);
    expect(streams[0].starts).toBe(1);
    expect(runtime.loading.value).toBe(false);
    expect(runtime.connected.value).toBe(true);
  });

  it("列表失败时仍建立实时连接（与迁移前一致）", async () => {
    const { factory, streams } = createFakeFactory();
    const runtime = useChannelRuntime({ onPayload: () => {}, streamFactory: factory });
    await runtime.startAfter(Promise.reject(new Error("boom")));
    expect(streams).toHaveLength(1);
  });

  it("P1：页面在列表返回前卸载时，旧响应不会启动流", async () => {
    const { factory, streams } = createFakeFactory();
    let resolveList: (value: unknown) => void = () => {};
    const ready = new Promise((resolve) => {
      resolveList = resolve;
    });
    const runtime = useChannelRuntime({ onPayload: () => {}, streamFactory: factory });

    const starting = runtime.startAfter(ready);
    runtime.stop();
    resolveList(undefined);
    await starting;

    expect(streams).toHaveLength(0);
  });

  it("P1：重新启动后旧代次的 ready 不会启动第二条流", async () => {
    const { factory, streams } = createFakeFactory();
    const first = { resolve: null as null | ((value: unknown) => void) };
    const second = { resolve: null as null | ((value: unknown) => void) };
    const firstReady = new Promise((resolve) => {
      first.resolve = resolve;
    });
    const secondReady = new Promise((resolve) => {
      second.resolve = resolve;
    });
    const runtime = useChannelRuntime({ onPayload: () => {}, streamFactory: factory });

    const firstStart = runtime.startAfter(firstReady);
    runtime.stop();
    const secondStart = runtime.startAfter(secondReady);

    first.resolve?.(undefined);
    second.resolve?.(undefined);
    await Promise.all([firstStart, secondStart]);

    expect(streams).toHaveLength(1);
    expect(streams[0].starts).toBe(1);
  });

  it("stop() 关闭流并重置状态", async () => {
    const { factory, streams } = createFakeFactory();
    const runtime = useChannelRuntime({ onPayload: () => {}, streamFactory: factory });
    await runtime.startAfter(Promise.resolve());
    expect(runtime.connected.value).toBe(true);

    runtime.stop();
    expect(streams[0].stops).toBe(1);
    expect(runtime.status.value).toBe("idle");
  });

  it("停止后不再转发 runtime 事件", async () => {
    const onPayload = vi.fn();
    let emit: (payload: unknown) => void = () => {};
    const factory: ChannelRuntimeStreamFactory = (options) => {
      emit = (payload) => options.events.runtime(payload);
      return { start: () => {}, stop: () => {} };
    };
    const runtime = useChannelRuntime({ onPayload, streamFactory: factory });
    await runtime.startAfter(Promise.resolve());

    emit({ channels: [{ id: "c1" }] });
    expect(onPayload).toHaveBeenCalledTimes(1);

    runtime.stop();
    emit({ channels: [{ id: "c1" }] });
    expect(onPayload).toHaveBeenCalledTimes(1);
  });
});
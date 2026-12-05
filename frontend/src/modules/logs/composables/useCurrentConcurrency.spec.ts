import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { effectScope, type EffectScope } from "vue";
import type { CurrentConcurrencyStatus } from "../api/logs";

const mocks = vi.hoisted(() => ({
  createStream: vi.fn(),
  start: vi.fn(),
  stop: vi.fn(),
}));

vi.mock("../api/logs", () => ({
  createCurrentConcurrencyStream: mocks.createStream,
}));

import { useCurrentConcurrency } from "./useCurrentConcurrency";

let scope: EffectScope | null = null;
let callbacks: {
  onQueue: (payload: unknown) => void;
  onStatus: (status: CurrentConcurrencyStatus) => void;
};

function setup() {
  scope = effectScope();
  const concurrency = scope.run(() => useCurrentConcurrency());
  if (!concurrency) throw new Error("concurrency did not initialize");
  concurrency.start();
  return concurrency;
}

beforeEach(() => {
  vi.clearAllMocks();
  mocks.createStream.mockImplementation((options) => {
    callbacks = options;
    return { start: mocks.start, stop: mocks.stop, status: "idle" };
  });
});

afterEach(() => {
  scope?.stop();
  scope = null;
});

describe("useCurrentConcurrency", () => {
  it("首个快照到达前保持未知，重复启动不创建额外连接", () => {
    const concurrency = setup();
    concurrency.start();
    expect(concurrency.count.value).toBeNull();
    expect(concurrency.statusLabel.value).toBe("连接中");
    expect(mocks.createStream).toHaveBeenCalledTimes(1);
    expect(mocks.start).toHaveBeenCalledTimes(1);
  });

  it("只汇总各渠道处理中请求，不重复累计模型明细或排队数", () => {
    const concurrency = setup();
    callbacks.onStatus("live");
    callbacks.onQueue({
      channels: [
        { processing_count: 2, queued_count: 8, models: [{ processing_count: 2 }] },
        { processing_count: 3, models: [{ processing_count: 3 }] },
      ],
    });
    expect(concurrency.count.value).toBe(5);
    expect(concurrency.statusLabel.value).toBe("实时更新");
  });

  it("空渠道快照是有效的零并发", () => {
    const concurrency = setup();
    callbacks.onStatus("live");
    callbacks.onQueue({ channels: [] });
    expect(concurrency.count.value).toBe(0);
  });

  it.each([
    null,
    {},
    { channels: null },
    { channels: [{}] },
    { channels: [{ processing_count: -1 }] },
    { channels: [{ processing_count: 1.5 }] },
    { channels: [{ processing_count: "3" }] },
    { channels: [{ processing_count: Number.NaN }] },
    { channels: [{ processing_count: Number.MAX_SAFE_INTEGER }, { processing_count: 1 }] },
  ])("损坏快照不被误报为零或部分并发：%j", (payload) => {
    const concurrency = setup();
    callbacks.onStatus("live");
    callbacks.onQueue({ channels: [{ processing_count: 4 }] });
    callbacks.onQueue(payload);
    expect(concurrency.count.value).toBeNull();
    expect(concurrency.statusLabel.value).toBe("等待更新");
  });

  it("断连清除旧计数，重连后等待新快照而非累计旧计数", () => {
    const concurrency = setup();
    callbacks.onStatus("live");
    callbacks.onQueue({ channels: [{ processing_count: 4 }] });
    callbacks.onStatus("disconnected");
    expect(concurrency.count.value).toBeNull();
    expect(concurrency.statusLabel.value).toBe("连接已断开");
    callbacks.onStatus("connecting");
    callbacks.onStatus("live");
    expect(concurrency.count.value).toBeNull();
    callbacks.onQueue({ channels: [{ processing_count: 2 }] });
    expect(concurrency.count.value).toBe(2);
  });

  it("作用域销毁会停止连接，并丢弃迟到的快照和状态回调", () => {
    const concurrency = setup();
    scope?.stop();
    callbacks.onQueue({ channels: [{ processing_count: 9 }] });
    callbacks.onStatus("live");
    expect(mocks.stop).toHaveBeenCalledTimes(1);
    expect(concurrency.count.value).toBeNull();
    expect(concurrency.status.value).toBe("idle");
  });

  it("手动停止后可重新启动，作用域销毁不重复停止已关闭连接", () => {
    const concurrency = setup();
    concurrency.stop();
    concurrency.start();
    expect(mocks.start).toHaveBeenCalledTimes(2);
    concurrency.stop();
    scope?.stop();
    expect(mocks.stop).toHaveBeenCalledTimes(2);
    concurrency.start();
    expect(mocks.start).toHaveBeenCalledTimes(2);
  });
});

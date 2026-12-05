import { describe, expect, it } from "vitest";
import {
  ERROR_STATUS_LABELS,
  QUEUE_STATUS_LABELS,
  isStreamConnected,
  isStreamLoading,
  streamStatusText,
} from "./streams";

describe("streamStatusText", () => {
  it("队列流文案与旧页面一致", () => {
    expect(streamStatusText("idle", QUEUE_STATUS_LABELS)).toBe("连接中");
    expect(streamStatusText("connecting", QUEUE_STATUS_LABELS)).toBe("连接中");
    expect(streamStatusText("live", QUEUE_STATUS_LABELS)).toBe("实时更新中");
    expect(streamStatusText("disconnected", QUEUE_STATUS_LABELS)).toBe("未连接");
  });

  it("错误流文案与旧页面一致", () => {
    expect(streamStatusText("idle", ERROR_STATUS_LABELS)).toBe("获取中");
    expect(streamStatusText("connecting", ERROR_STATUS_LABELS)).toBe("获取中");
    expect(streamStatusText("live", ERROR_STATUS_LABELS)).toBe("实时更新中");
    expect(streamStatusText("disconnected", ERROR_STATUS_LABELS)).toBe("未连接");
  });
});

describe("连接/加载语义", () => {
  it("只有 live 视为已连接", () => {
    expect(isStreamConnected("live")).toBe(true);
    expect(isStreamConnected("connecting")).toBe(false);
    expect(isStreamConnected("disconnected")).toBe(false);
  });

  it("空闲/连接中视为加载中", () => {
    expect(isStreamLoading("idle")).toBe(true);
    expect(isStreamLoading("connecting")).toBe(true);
    expect(isStreamLoading("live")).toBe(false);
    expect(isStreamLoading("disconnected")).toBe(false);
  });
});

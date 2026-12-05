import { describe, expect, it } from "vitest";
import { applyChannelRuntimePayload } from "./channelRuntime";
import type { Channel } from "../api/channels";

function channel(id: string, overrides: Partial<Channel> = {}): Channel {
  return {
    owner_username: "alice",
    id,
    name: id,
    group_name: "",
    type: "chat",
    baseurl: "https://example.com",
    apikey: "key",
    auth_mode: "config",
    headers: {},
    timeout_seconds: 120,
    circuit_break_duration_seconds: 0,
    retry_count: 3,
    priority: 0,
    capacity: 3,
    active_requests: 0,
    compat: {},
    models: [],
    enabled: true,
    health_status: "healthy",
    ...overrides
  };
}

describe("applyChannelRuntimePayload", () => {
  it("只覆盖运行时字段，不改动列表顺序与静态配置", () => {
    const channels = [
      channel("a", { name: "渠道 A", capacity: 3, active_requests: 1 }),
      channel("b", { name: "渠道 B", capacity: 5, active_requests: 0 })
    ];

    const next = applyChannelRuntimePayload(channels, {
      channels: [
        { id: "a", active_requests: 2, health_status: "open", capacity: 4, enabled: false },
        { id: "b", active_requests: 1, health_status: "half_open" }
      ]
    });

    expect(next.map((item) => item.id)).toEqual(["a", "b"]);
    expect(next[0]).toMatchObject({
      name: "渠道 A",
      active_requests: 2,
      health_status: "open",
      capacity: 4,
      enabled: false
    });
    // 快照缺省字段沿用原渠道值
    expect(next[1]).toMatchObject({ active_requests: 1, health_status: "half_open", capacity: 5, enabled: true });
    // 不修改入参
    expect(channels[0].active_requests).toBe(1);
  });

  it("空快照返回原列表引用，避免无意义重渲染", () => {
    const channels = [channel("a")];
    expect(applyChannelRuntimePayload(channels, { channels: [] })).toBe(channels);
    expect(applyChannelRuntimePayload(channels, null)).toBe(channels);
  });

  it("忽略快照里不存在的渠道 id", () => {
    const channels = [channel("a")];
    const next = applyChannelRuntimePayload(channels, { channels: [{ id: "missing", active_requests: 9 }] });
    expect(next.map((item) => item.id)).toEqual(["a"]);
    // 未命中的行保持原对象引用（不做无意义的深拷贝）
    expect(next[0]).toBe(channels[0]);
  });
});

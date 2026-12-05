import { describe, expect, it } from "vitest";
import {
  buildGroupedChannelSections,
  compareChannelType,
  countDistinctNonEmpty
} from "./channelGrouping";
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

describe("buildGroupedChannelSections", () => {
  it("按分组与 Base URL 聚合，未分组排最后", () => {
    const sections = buildGroupedChannelSections([
      channel("a1", { group_name: "组B", baseurl: "https://b" }),
      channel("a2", { group_name: "", baseurl: "https://x" }),
      channel("a3", { group_name: "组A", baseurl: "https://a" }),
      channel("a4", { group_name: "组A", baseurl: "https://a", type: "messages", enabled: false })
    ]);

    expect(sections.map((section) => section.label)).toEqual(["组A", "组B", "未分组"]);
    const groupA = sections[0];
    expect(groupA.channelCount).toBe(2);
    expect(groupA.enabledCount).toBe(1);
    expect(groupA.baseUrlGroups[0].channels.map((item) => item.id)).toEqual(["a3", "a4"]);
    expect(groupA.baseUrlGroups[0].types).toEqual(["messages", "chat"]);
  });

  it("组内按渠道数量降序、Base URL 升序", () => {
    const sections = buildGroupedChannelSections([
      channel("a1", { group_name: "G", baseurl: "https://b" }),
      channel("a2", { group_name: "G", baseurl: "https://a" }),
      channel("a3", { group_name: "G", baseurl: "https://a" })
    ]);
    expect(sections[0].baseUrlGroups.map((group) => group.baseurl)).toEqual(["https://a", "https://b"]);
  });

  it("空列表返回空数组", () => {
    expect(buildGroupedChannelSections([])).toEqual([]);
    expect(buildGroupedChannelSections(null)).toEqual([]);
  });
});

describe("compareChannelType", () => {
  it("responses -> messages -> chat -> 其它", () => {
    expect(["chat", "messages", "responses", "images"].sort(compareChannelType)).toEqual([
      "responses",
      "messages",
      "chat",
      "images"
    ]);
  });
});

describe("countDistinctNonEmpty", () => {
  it("忽略空白与重复", () => {
    expect(countDistinctNonEmpty(["a", " a ", "", null, "b"])).toBe(2);
  });
});

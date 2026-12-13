import { describe, expect, it } from "vitest";
import {
  CHANNEL_COLUMN_DEFINITIONS,
  CHANNEL_COLUMNS_STORAGE_KEY,
  DEFAULT_CHANNEL_COLUMN_KEYS,
  isChannelColumnVisible,
} from "./channelColumns";

describe("channelColumns", () => {
  it("保留原存储键、全部默认列及唯一超管选项", () => {
    expect(CHANNEL_COLUMNS_STORAGE_KEY).toBe("opencodex-channel-columns");
    expect(DEFAULT_CHANNEL_COLUMN_KEYS).toEqual([
      "owner_username", "group_name", "name", "type", "baseurl",
      "priority", "capacity", "health_status", "enabled",
    ]);
    expect(CHANNEL_COLUMN_DEFINITIONS.filter(column => column.superadminOnly)).toEqual([
      { key: "owner_username", label: "所属用户", superadminOnly: true },
    ]);
    expect(CHANNEL_COLUMN_DEFINITIONS.map(column => column.label)).toEqual([
      "所属用户", "分组", "名称", "服务类型", "Base URL", "优先级", "容量状态", "健康状态", "状态开关",
    ]);
  });

  it("未勾选列在任何宽度都不可见", () => {
    expect(isChannelColumnVisible("name", [], false)).toBe(false);
    expect(isChannelColumnVisible("owner_username", ["name"], false)).toBe(false);
  });

  it("窄桌面只暂时隐藏所属用户，不修改已选列", () => {
    const selected = [...DEFAULT_CHANNEL_COLUMN_KEYS];
    expect(isChannelColumnVisible("owner_username", selected, true)).toBe(false);
    expect(isChannelColumnVisible("name", selected, true)).toBe(true);
    expect(isChannelColumnVisible("owner_username", selected, false)).toBe(true);
    expect(selected).toEqual(DEFAULT_CHANNEL_COLUMN_KEYS);
  });

  it("保留旧设置未知 key 的原 includes 语义，不自动过滤", () => {
    expect(isChannelColumnVisible("legacy", ["name", "legacy"], false)).toBe(true);
    expect(isChannelColumnVisible("legacy", ["name"], false)).toBe(false);
  });
});

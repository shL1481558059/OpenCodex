import { describe, expect, it } from "vitest";
import {
  buildBulkChannelPatch,
  buildBulkEditDraft,
  createBulkEditDraft,
  createBulkEditFields,
  isBulkEditDirty
} from "./channelBulkEdit";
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

describe("buildBulkEditDraft", () => {
  it("取所选渠道的公共值", () => {
    const draft = buildBulkEditDraft([
      channel("a", { group_name: " g1 ", priority: 2, capacity: 4 }),
      channel("b", { group_name: "g1", priority: 2, capacity: 4 })
    ]);
    expect(draft.group_name).toBe("g1");
    expect(draft.priority).toBe(2);
    expect(draft.capacity).toBe(4);
  });

  it("不一致的字段回落到默认值", () => {
    const draft = buildBulkEditDraft([
      channel("a", { group_name: "g1", priority: 1 }),
      channel("b", { group_name: "g2", priority: 5 })
    ]);
    expect(draft.group_name).toBe("");
    expect(draft.priority).toBe(0);
  });

  it("空选择返回默认草稿", () => {
    expect(buildBulkEditDraft([])).toEqual(createBulkEditDraft());
  });
});

describe("isBulkEditDirty", () => {
  it("未勾选任何字段时不脏", () => {
    expect(isBulkEditDirty(createBulkEditFields())).toBe(false);
  });

  it("勾选任意字段即视为脏（即使字段值仍是预填默认值）", () => {
    const fields = createBulkEditFields();
    fields.capacity = true;
    expect(isBulkEditDirty(fields)).toBe(true);
  });

  it("取消勾选后重新变干净", () => {
    const fields = createBulkEditFields();
    fields.priority = true;
    expect(isBulkEditDirty(fields)).toBe(true);
    fields.priority = false;
    expect(isBulkEditDirty(fields)).toBe(false);
  });
});

describe("buildBulkChannelPatch", () => {
  it("只包含勾选字段并做类型转换", () => {
    const fields = createBulkEditFields();
    fields.priority = true;
    fields.capacity = true;
    const draft = { ...createBulkEditDraft(), priority: 3, capacity: 6 };
    expect(buildBulkChannelPatch(fields, draft)).toEqual({ priority: 3, capacity: 6 });
  });

  it("未勾选任何字段时抛错", () => {
    expect(() => buildBulkChannelPatch(createBulkEditFields(), createBulkEditDraft())).toThrow(
      "请选择要修改的字段"
    );
  });

  it("非法整数给出带字段名的中文错误", () => {
    const fields = createBulkEditFields();
    fields.capacity = true;
    expect(() => buildBulkChannelPatch(fields, { ...createBulkEditDraft(), capacity: 0 })).toThrow(
      "容量必须是大于等于 1 的整数"
    );
    expect(() => buildBulkChannelPatch(fields, { ...createBulkEditDraft(), capacity: 1.5 })).toThrow(
      "容量必须是大于等于 1 的整数"
    );
  });

  it("分组字段做去空白处理", () => {
    const fields = createBulkEditFields();
    fields.group_name = true;
    expect(buildBulkChannelPatch(fields, { ...createBulkEditDraft(), group_name: " 组 " })).toEqual({
      group_name: "组"
    });
  });
});

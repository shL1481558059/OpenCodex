import { describe, expect, it } from "vitest";
import type { AccessApiKey } from "../api/apiKeys";
import {
  buildApiKeyExportPayload,
  buildCreateApiKeyPayload,
  buildToggleApiKeyPayload,
  parseApiKeyImportText,
  summarizeApiKeys,
} from "./apiKeyState";

function key(overrides: Partial<AccessApiKey> = {}): AccessApiKey {
  return {
    id: "k1",
    owner_username: "alice",
    name: "本机 Codex",
    key_prefix: "sk-abc",
    key_suffix: "xyz",
    masked_key: "sk-abc***xyz",
    enabled: true,
    created_at: 1774000000,
    updated_at: 1774000100,
    last_used_at: null,
    key: null,
    ...overrides,
  };
}

describe("parseApiKeyImportText", () => {
  it("解析 { keys: [...] } 与裸数组两种历史格式", () => {
    const wrapped = parseApiKeyImportText(
      JSON.stringify({ keys: [{ owner_username: "bob", name: "k", key: "sk-1", enabled: false }] }),
    );
    expect(wrapped).toEqual({
      ok: true,
      keys: [{ owner_username: "bob", name: "k", key: "sk-1", enabled: false }],
    });

    const bare = parseApiKeyImportText(JSON.stringify([{ name: "k2", key: "sk-2" }]));
    expect(bare).toEqual({
      ok: true,
      keys: [{ owner_username: undefined, name: "k2", key: "sk-2", enabled: true }],
    });
  });

  it("缺少 keys 数组时返回错误文案且不抛异常", () => {
    expect(parseApiKeyImportText(JSON.stringify({ foo: 1 }))).toEqual({
      ok: false,
      error: "导入文件格式不正确：缺少 keys 数组",
    });
    expect(parseApiKeyImportText(JSON.stringify("nope"))).toEqual({
      ok: false,
      error: "导入文件格式不正确：缺少 keys 数组",
    });
  });

  it("非法 JSON 返回解析错误", () => {
    const result = parseApiKeyImportText("{not-json");
    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.error.length).toBeGreaterThan(0);
      expect(result.error).not.toBe("导入文件格式不正确：缺少 keys 数组");
    }
  });

  it("null 条目按后端语义忽略，非对象条目归一化为空字段", () => {
    expect(parseApiKeyImportText(JSON.stringify({ keys: [null, "x"] }))).toEqual({
      ok: true,
      keys: [{ owner_username: undefined, name: "", key: "", enabled: true }],
    });
  });
});

describe("buildCreateApiKeyPayload", () => {
  it("超管带归属用户时提交 owner_username", () => {
    expect(buildCreateApiKeyPayload({ name: "k", owner_username: "bob" }, true)).toEqual({
      name: "k",
      owner_username: "bob",
    });
  });

  it("普通用户忽略 owner_username；超管留空也不提交", () => {
    expect(buildCreateApiKeyPayload({ name: "k", owner_username: "bob" }, false)).toEqual({ name: "k" });
    expect(buildCreateApiKeyPayload({ name: "k", owner_username: "" }, true)).toEqual({ name: "k" });
  });
});

describe("buildToggleApiKeyPayload", () => {
  it("把当前启用状态取反（缺省视为启用，与既有列表语义一致）", () => {
    expect(buildToggleApiKeyPayload(true)).toEqual({ enabled: false });
    expect(buildToggleApiKeyPayload(false)).toEqual({ enabled: true });
    expect(buildToggleApiKeyPayload(undefined)).toEqual({ enabled: false });
  });
});

describe("buildApiKeyExportPayload", () => {
  it("导出字段与既有格式一致", () => {
    const payload = buildApiKeyExportPayload(
      [
        key({ key: "sk-plain" }),
        key({ id: "k2", name: "", owner_username: "", enabled: false, key: undefined as unknown as null }),
      ],
      "2026-12-05T00:00:00.000Z",
    );

    expect(payload).toEqual({
      exported_at: "2026-12-05T00:00:00.000Z",
      type: "api_keys",
      keys: [
        { owner_username: "alice", name: "本机 Codex", key: "sk-plain", enabled: true },
        { owner_username: "", name: "", key: "", enabled: false },
      ],
    });
  });
});

describe("summarizeApiKeys", () => {
  it("统计总数、启用数与最近使用时间", () => {
    expect(
      summarizeApiKeys([
        key({ last_used_at: 100 }),
        key({ id: "k2", enabled: false, last_used_at: 300 }),
        key({ id: "k3", last_used_at: null }),
      ]),
    ).toEqual({ total: 3, enabledCount: 2, lastUsedAt: 300 });
  });

  it("空列表返回零值", () => {
    expect(summarizeApiKeys([])).toEqual({ total: 0, enabledCount: 0, lastUsedAt: 0 });
  });
});

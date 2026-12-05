import { test } from "node:test";
import assert from "node:assert/strict";
import {
  applyWebSearchTestKeyResult,
  assignWebSearchKeyDraft,
  buildWebSearchExportPayload,
  buildWebSearchImportPayload,
  buildWebSearchKeyFromDraft,
  buildWebSearchSavePayload,
  cloneWebSearchConfig,
  countEnabledWebSearchKeys,
  createWebSearchClientId,
  defaultWebSearchConfig,
  defaultWebSearchKeyDraft,
  defaultWebSearchKeyUsageLimit,
  displayMs,
  formatWebSearchMode,
  formatWebSearchProvider,
  formatWebSearchTestResult,
  maskWebSearchKey,
  normalizeNonNegativeInteger,
  normalizePositiveInteger,
  normalizeWebSearchConfig,
  normalizeWebSearchKeys,
  normalizeWebSearchMode,
  normalizeWebSearchProvider,
  normalizeWebSearchProviders,
  normalizeWebSearchStrict,
  normalizeWebSearchTestResult,
  sumWebSearchUsage,
  webSearchKeyUsageLimit,
} from "./webSearchState.ts";

test("服务商规范化：去空、小写、去重并保证至少一个", () => {
  assert.deepEqual(normalizeWebSearchProviders(undefined), ["tavily"]);
  assert.deepEqual(normalizeWebSearchProviders([]), ["tavily"]);
  assert.deepEqual(normalizeWebSearchProviders([" Tavily ", "KEENABLE", "tavily", ""]), [
    "tavily",
    "keenable",
  ]);
  assert.equal(normalizeWebSearchProvider("unknown", ["tavily", "keenable"]), "tavily");
  assert.equal(normalizeWebSearchProvider(undefined, ["keenable", "tavily"]), "keenable");
  assert.equal(normalizeWebSearchProvider("Tavily", ["keenable", "tavily"]), "tavily");
});

test("服务商展示名保持既有品牌文案", () => {
  assert.equal(formatWebSearchProvider("tavily"), "Tavily");
  assert.equal(formatWebSearchProvider("Keenable"), "Keenable");
  assert.equal(formatWebSearchProvider("custom"), "custom");
  assert.equal(formatWebSearchProvider(undefined), "Tavily");
});

test("模式与严格模式规范化保持既有默认值", () => {
  assert.equal(normalizeWebSearchMode("simulate"), "simulate");
  assert.equal(normalizeWebSearchMode(" DISABLED "), "disabled");
  assert.equal(normalizeWebSearchMode("bogus"), "convert");
  assert.equal(normalizeWebSearchMode(undefined), "convert");
  assert.equal(formatWebSearchMode("simulate"), "模拟");
  assert.equal(formatWebSearchMode("convert"), "转换");
  assert.equal(formatWebSearchMode("disabled"), "关闭");
  assert.equal(formatWebSearchMode(undefined), "转换");
  assert.equal(normalizeWebSearchStrict(undefined), true);
  assert.equal(normalizeWebSearchStrict(false), false);
  assert.equal(normalizeWebSearchStrict("false"), true);
});

test("整数规范化与 Key 限额回落", () => {
  assert.equal(normalizePositiveInteger(12.9, 5), 12);
  assert.equal(normalizePositiveInteger(0, 5), 5);
  assert.equal(normalizePositiveInteger("abc", 5), 5);
  assert.equal(normalizeNonNegativeInteger(0, 7), 0);
  assert.equal(normalizeNonNegativeInteger(-1, 7), 7);
  assert.equal(defaultWebSearchKeyUsageLimit({}), 1000);
  assert.equal(defaultWebSearchKeyUsageLimit({ default_key_usage_limit: 300 }), 300);
  assert.equal(webSearchKeyUsageLimit({ usage_limit: 42 }, 1000), 42);
  assert.equal(webSearchKeyUsageLimit({ key_usage_limit: 43 }, 1000), 43);
  assert.equal(webSearchKeyUsageLimit({}, 1000), 1000);
  assert.equal(webSearchKeyUsageLimit({ usage_limit: 0 }, 500), 500);
});

test("默认配置与克隆互不影响", () => {
  assert.deepEqual(defaultWebSearchConfig(), {
    mode: "convert",
    strict: true,
    providers: ["tavily"],
    default_key_usage_limit: 1000,
    keys: [],
  });
  const config = normalizeWebSearchConfig({
    mode: "disabled",
    strict: false,
    providers: ["tavily", "keenable"],
    default_key_usage_limit: 300,
    keys: [{ id: "a", provider: "tavily", key: "k1", usage_count: 2 }],
  });
  const clone = cloneWebSearchConfig(config);
  clone.keys[0].key = "changed";
  clone.providers.push("x");
  assert.equal(config.keys[0].key, "k1");
  assert.deepEqual(config.providers, ["tavily", "keenable"]);
});

test("服务端 Key 规范化：client_id 稳定、兼容 api_key、保留明文", () => {
  const keys = normalizeWebSearchKeys(
    [
      { id: "uuid-1", provider: "Tavily", key: "tvly-123", usage_count: "3", usage_limit: 12 },
      { id: null, provider: "keenable", api_key: "kk-1", enabled: false },
      "broken",
    ],
    ["tavily", "keenable"],
    100,
    1234,
  );
  assert.equal(keys.length, 3);
  assert.equal(keys[0].client_id, "saved-uuid-1");
  assert.equal(keys[0].provider, "tavily");
  assert.equal(keys[0].usage_count, 3);
  assert.equal(keys[0].usage_limit, 12);
  assert.equal(keys[1].client_id, "new-1-1234");
  assert.equal(keys[1].key, "kk-1");
  assert.equal(keys[1].enabled, false);
  assert.equal(keys[1].usage_limit, 100);
  assert.equal(keys[2].key, "");
  assert.equal(keys[2].provider, "tavily");
});

test("配置规范化兼容 key_usage_limit 别名并回填默认值", () => {
  const config = normalizeWebSearchConfig({
    mode: "simulate",
    providers: [],
    key_usage_limit: 250,
    keys: [{ id: "id-1", provider: "tavily", key: "k", key_usage_limit: 30 }],
  });
  assert.equal(config.mode, "simulate");
  assert.equal(config.strict, true);
  assert.deepEqual(config.providers, ["tavily"]);
  assert.equal(config.default_key_usage_limit, 250);
  assert.equal(config.keys[0].usage_limit, 30);
});

test("保存载荷：裁剪 Key、保留 id、空 Key 按序号报错", () => {
  const config = normalizeWebSearchConfig({
    mode: "disabled",
    strict: false,
    providers: ["tavily", "keenable"],
    default_key_usage_limit: 500,
    keys: [
      { id: "id-1", provider: "tavily", key: "  tvly-1  ", usage_count: 1, usage_limit: 10 },
      { id: null, provider: "keenable", key: "kk-1", enabled: false },
    ],
  });
  const payload = buildWebSearchSavePayload(config);
  assert.deepEqual(payload.mode, "disabled");
  assert.deepEqual(payload.strict, false);
  assert.equal(payload.keys.length, 2);
  assert.equal(payload.keys[0].id, "id-1");
  assert.equal(payload.keys[0].key, "tvly-1");
  assert.equal(payload.keys[0].usage_limit, 10);
  assert.equal(payload.keys[1].id, undefined);
  assert.equal(JSON.stringify(payload.keys[1]).includes('"id"'), false);
  assert.equal(payload.keys[1].enabled, false);
  assert.equal(payload.keys[1].usage_limit, 500);

  const broken = normalizeWebSearchConfig({
    keys: [
      { id: "a", key: "ok" },
      { id: "b", key: "   " },
    ],
  });
  assert.throws(() => buildWebSearchSavePayload(broken), /第 2 个 Web Search Key 不能为空/);
});

test("导出载荷包含时间戳、模式与限额", () => {
  const config = normalizeWebSearchConfig({
    mode: "convert",
    strict: true,
    default_key_usage_limit: 800,
    keys: [{ id: "a", provider: "tavily", key: "k", enabled: false, usage_count: 4 }],
  });
  const payload = buildWebSearchExportPayload(config, "2026-12-05T00:00:00.000Z");
  assert.deepEqual(payload, {
    exported_at: "2026-12-05T00:00:00.000Z",
    type: "web_search",
    mode: "convert",
    strict: true,
    key_usage_limit: 800,
    keys: [
      {
        provider: "tavily",
        key: "k",
        enabled: false,
        usage_count: 4,
        usage_limit: 800,
      },
    ],
  });
});

test("导入解析：校验 keys/mode，保留原始 keys 与限额回落", () => {
  const payload = buildWebSearchImportPayload(
    '{"mode":"disabled","strict":false,"mode_extra":1,"keys":[{"provider":"tavily","key":"k"}]}',
    700,
  );
  assert.equal(payload.mode, "disabled");
  assert.equal(payload.strict, false);
  assert.equal(payload.key_usage_limit, 700);
  assert.equal((payload.keys || []).length, 1);

  const withLimit = buildWebSearchImportPayload(
    '{"mode":"simulate","key_usage_limit":123,"keys":[]}',
    700,
  );
  assert.equal(withLimit.key_usage_limit, 123);

  assert.throws(
    () => buildWebSearchImportPayload('{"mode":"simulate"}', 700),
    /缺少 keys 数组/,
  );
  assert.throws(() => buildWebSearchImportPayload('{"keys":[]}', 700), /缺少 mode/);
  assert.throws(() => buildWebSearchImportPayload("{", 700), SyntaxError);
});

test("抽屉草稿与待保存 Key：默认值、编辑回填、校验文案", () => {
  const draft = defaultWebSearchKeyDraft(["keenable", "tavily"], 320);
  assert.equal(draft.provider, "keenable");
  assert.equal(draft.usage_limit, 320);
  assert.equal(draft.enabled, true);
  assert.equal(draft.id, null);

  const saved = normalizeWebSearchKeys(
    [{ id: "id-1", provider: "tavily", key: "tvly-1", usage_count: 5, usage_limit: 50 }],
    ["tavily"],
    1000,
  )[0];
  const editing = assignWebSearchKeyDraft(saved, ["tavily"], 1000);
  assert.equal(editing.client_id, "saved-id-1");
  assert.equal(editing.id, "id-1");
  assert.equal(editing.key, "tvly-1");
  assert.equal(editing.usage_count, 5);
  assert.equal(editing.usage_limit, 50);

  const built = buildWebSearchKeyFromDraft({ ...editing, key: "  new-key  " }, ["tavily"], 500, 7);
  assert.equal(built.key, "new-key");
  assert.equal(built.id, "id-1");
  assert.equal(built.client_id, "saved-id-1");
  assert.equal(createWebSearchClientId(7).startsWith("new-7-"), true);

  assert.throws(
    () => buildWebSearchKeyFromDraft({ ...draft, key: "  " }, ["tavily"], 500, 7),
    /Web Search Key 不能为空/,
  );
  assert.throws(
    () => buildWebSearchKeyFromDraft({ ...draft, key: "k", usage_count: -2 }, ["tavily"], 500, 7),
    /已用次数必须是大于等于 0 的整数/,
  );
  assert.throws(
    () =>
      buildWebSearchKeyFromDraft(
        { ...draft, key: "k", usage_limit: 0, key_usage_limit: 0 },
        ["tavily"],
        500,
        7,
      ),
    /单 Key 调用上限必须大于 0/,
  );
});

test("启用数与累计调用统计", () => {
  const keys = normalizeWebSearchKeys(
    [
      { id: "a", key: "k1", usage_count: 1, usage_limit: 10 },
      { id: "b", key: "k2", usage_count: 10, usage_limit: 10 },
      { id: "c", key: "k3", enabled: false, usage_count: 2, usage_limit: 10 },
    ],
    ["tavily"],
    10,
  );
  assert.equal(countEnabledWebSearchKeys(keys, 10), 1);
  assert.equal(sumWebSearchUsage(keys), 13);
});

test("测试 Key 结果合并：更新用量并保留明文", () => {
  const keys = normalizeWebSearchKeys(
    [{ id: "id-1", key: "tvly-plaintext", usage_count: 2, usage_limit: 50 }],
    ["tavily"],
    1000,
  );
  const next = applyWebSearchTestKeyResult(
    keys,
    { id: "id-1", provider: "tavily", usage_count: 3, usage_limit: 50, key_usage_limit: 50 },
    ["tavily"],
    1000,
  );
  assert.equal(next[0].usage_count, 3);
  assert.equal(next[0].key, "tvly-plaintext");
  assert.equal(keys[0].usage_count, 2);
  assert.equal(
    applyWebSearchTestKeyResult(keys, { id: "missing" }, ["tavily"], 1000),
    keys,
  );
});

test("测试结果规范化与展示文案", () => {
  const view = normalizeWebSearchTestResult(
    {
      ok: true,
      duration_ms: 15,
      key: { id: "id-1", provider: "tavily", usage_count: 3, usage_limit: 5 },
      result: {
        summary: { answer: "答案", results: [{ title: "标题", url: "https://example.com" }] },
      },
    },
    ["tavily"],
    1000,
  );
  assert.equal(view.ok, true);
  assert.equal(view.key.usage_count, 3);
  assert.equal(displayMs(view.duration_ms), "15 ms");
  assert.equal(
    formatWebSearchTestResult(view),
    "答案\n\n1. 标题\nhttps://example.com",
  );

  assert.equal(
    formatWebSearchTestResult({ ok: false, result: { error: "boom" } }),
    "boom",
  );
  assert.equal(formatWebSearchTestResult({ ok: false }), "Web Search 请求失败");
  assert.equal(formatWebSearchTestResult(null), "");
  assert.equal(normalizeWebSearchTestResult(null, [], 1000), null);
});

test("Key 掩码与耗时展示保持既有样式", () => {
  assert.equal(maskWebSearchKey(""), "-");
  assert.equal(maskWebSearchKey("abcd"), "****");
  assert.equal(maskWebSearchKey("1234567890"), "1234**7890");
  const longKey = "abcdefghijklmnopqrstuvwxyz0123456789";
  assert.equal(maskWebSearchKey(longKey), "abcd" + "*".repeat(16) + "6789");
  assert.equal(displayMs(null), "-");
  assert.equal(displayMs(12), "12 ms");
});

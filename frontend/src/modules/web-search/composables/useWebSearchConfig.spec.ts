import { describe, expect, it, vi } from "vitest";
import { useWebSearchConfig, type WebSearchApiClient } from "./useWebSearchConfig";
import type {
  WebSearchConfigDto,
  WebSearchSavePayload,
  WebSearchTestKeyResponsePayload,
} from "../types";

const SAVE_FAILED = "保存失败";

function configDto(overrides: Partial<WebSearchConfigDto> = {}): WebSearchConfigDto {
  return {
    mode: "convert",
    strict: true,
    providers: ["tavily", "keenable"],
    default_key_usage_limit: 500,
    keys: [
      {
        id: "key-1",
        provider: "tavily",
        key: "tvly-first",
        enabled: true,
        usage_count: 2,
        usage_limit: 500,
      },
      {
        id: "key-2",
        provider: "keenable",
        key: "kk-second",
        enabled: true,
        usage_count: 1,
        usage_limit: 500,
      },
    ],
    ...overrides,
  };
}

function savedConfigFromPayload(payload: WebSearchSavePayload): WebSearchConfigDto {
  return {
    mode: payload.mode,
    strict: payload.strict,
    providers: ["tavily", "keenable"],
    default_key_usage_limit: 500,
    keys: payload.keys.map((key, index) => ({
      id: key.id ?? "server-key-" + index,
      provider: key.provider,
      key: key.key,
      enabled: key.enabled,
      usage_count: key.usage_count,
      usage_limit: key.usage_limit,
    })),
  };
}

function testKeyPayload(overrides: Partial<WebSearchTestKeyResponsePayload> = {}): WebSearchTestKeyResponsePayload {
  return {
    ok: true,
    duration_ms: 12,
    key: {
      id: "key-1",
      provider: "tavily",
      usage_count: 3,
      usage_limit: 500,
      key_usage_limit: 500,
    },
    result: { summary: { answer: "搜索结果" } },
    ...overrides,
  };
}

function createClient(overrides: Partial<WebSearchApiClient> = {}): WebSearchApiClient {
  return {
    readConfig: vi.fn(async () => configDto()),
    saveConfig: vi.fn(async (payload: WebSearchSavePayload) => savedConfigFromPayload(payload)),
    importConfig: vi.fn(async () => configDto()),
    testKey: vi.fn(async () => testKeyPayload()),
    ...overrides,
  };
}

function createNotifier() {
  return { success: vi.fn(), error: vi.fn() };
}

function failingClient(): WebSearchApiClient {
  return createClient({
    saveConfig: vi.fn(async () => {
      throw new Error(SAVE_FAILED);
    }),
  });
}

describe("已提交配置加载", () => {
  it("load 用服务端响应回填配置与模式草稿", async () => {
    const client = createClient({
      readConfig: vi.fn(async () => configDto({ mode: "simulate", strict: false })),
    });
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client, notifier });

    expect(ws.config.mode).toBe("convert");
    await expect(ws.load()).resolves.toBe(true);

    expect(ws.config.mode).toBe("simulate");
    expect(ws.config.strict).toBe(false);
    expect(ws.modeDraft.value).toBe("simulate");
    expect(ws.strictDraft.value).toBe(false);
    expect(ws.config.keys).toHaveLength(2);
    expect(ws.config.keys[0].client_id).toBe("saved-key-1");
    expect(ws.loading.value).toBe(false);
    expect(notifier.error).not.toHaveBeenCalled();
  });

  it("load 失败保留默认已提交配置并提示", async () => {
    const client = createClient({
      readConfig: vi.fn(async () => {
        throw new Error("读取失败");
      }),
    });
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client, notifier });

    await expect(ws.load()).resolves.toBe(false);
    expect(ws.config.keys).toHaveLength(0);
    expect(ws.config.mode).toBe("convert");
    expect(notifier.error).toHaveBeenCalledWith("读取失败");
    expect(ws.loading.value).toBe(false);
  });

  it("并发 load 时旧响应不覆盖新响应（代次守卫）", async () => {
    let resolveFirst!: (value: WebSearchConfigDto) => void;
    const first = new Promise<WebSearchConfigDto>((resolve) => {
      resolveFirst = resolve;
    });
    let calls = 0;
    const client = createClient({
      readConfig: vi.fn(() => {
        calls += 1;
        return calls === 1 ? first : Promise.resolve(configDto({ mode: "disabled" }));
      }),
    });
    const ws = useWebSearchConfig({ client, notifier: createNotifier() });

    const older = ws.load();
    await ws.load();
    expect(ws.config.mode).toBe("disabled");
    resolveFirst(configDto({ mode: "simulate" }));
    await older;
    expect(ws.config.mode).toBe("disabled");
  });
});

describe("模式切换事务", () => {
  it("切换成功：提交完整载荷并用服务端响应回填", async () => {
    const client = createClient();
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client, notifier });
    await ws.load();

    await expect(ws.handleModeChange("disabled")).resolves.toBe(true);

    expect(client.saveConfig).toHaveBeenCalledTimes(1);
    const payload = vi.mocked(client.saveConfig).mock.calls[0][0] as WebSearchSavePayload;
    expect(payload.mode).toBe("disabled");
    expect(payload.strict).toBe(true);
    expect(payload.keys).toHaveLength(2);
    expect(payload.keys[0].key).toBe("tvly-first");
    expect(ws.config.mode).toBe("disabled");
    expect(ws.modeDraft.value).toBe("disabled");
    expect(notifier.success).toHaveBeenCalledWith("Web Search 已切换为关闭模式");
    expect(ws.saving.value).toBe(false);
  });

  it("切换失败：已提交配置不变、草稿回退并提示，不显示成功", async () => {
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client: failingClient(), notifier });
    await ws.load();
    const snapshot = JSON.parse(JSON.stringify(ws.config));

    await expect(ws.handleModeChange("disabled")).resolves.toBe(false);

    expect(JSON.parse(JSON.stringify(ws.config))).toEqual(snapshot);
    expect(ws.config.mode).toBe("convert");
    expect(ws.modeDraft.value).toBe("convert");
    expect(notifier.error).toHaveBeenCalledWith(SAVE_FAILED);
    expect(notifier.success).not.toHaveBeenCalled();
    expect(ws.saving.value).toBe(false);
  });

  it("成功后以服务端响应为准（而不是本地候选值）回填", async () => {
    const client = createClient({
      saveConfig: vi.fn(async () => configDto({ mode: "simulate", keys: [] })),
    });
    const ws = useWebSearchConfig({ client, notifier: createNotifier() });
    await ws.load();

    await ws.handleModeChange("disabled");

    expect(ws.config.mode).toBe("simulate");
    expect(ws.modeDraft.value).toBe("simulate");
    expect(ws.config.keys).toHaveLength(0);
  });

  it("保存响应异常时重新拉取回填", async () => {
    let reads = 0;
    const client = createClient({
      readConfig: vi.fn(async () => {
        reads += 1;
        return reads === 1 ? configDto() : configDto({ mode: "disabled" });
      }),
      saveConfig: vi.fn(async () => ({}) as WebSearchConfigDto),
    });
    const ws = useWebSearchConfig({ client, notifier: createNotifier() });
    await ws.load();

    await expect(ws.handleModeChange("disabled")).resolves.toBe(true);
    expect(reads).toBe(2);
    expect(ws.config.mode).toBe("disabled");
  });

  it("严格模式切换失败同样不改已提交状态", async () => {
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client: failingClient(), notifier });
    await ws.load();

    await expect(ws.handleStrictChange(false)).resolves.toBe(false);

    expect(ws.config.strict).toBe(true);
    expect(ws.strictDraft.value).toBe(true);
    expect(notifier.error).toHaveBeenCalledWith(SAVE_FAILED);
  });

  it("严格模式切换成功提示文案保持", async () => {
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client: createClient(), notifier });
    await ws.load();

    await expect(ws.handleStrictChange(false)).resolves.toBe(true);
    expect(ws.config.strict).toBe(false);
    expect(notifier.success).toHaveBeenCalledWith("Web Search 严格模式已关闭");
  });
});

describe("Key 抽屉事务", () => {
  function draftKey(ws: ReturnType<typeof useWebSearchConfig>, key: string) {
    ws.openKeyDrawer();
    ws.keyDraft.provider = "tavily";
    ws.keyDraft.key = key;
    ws.keyDraft.usage_limit = 500;
  }

  it("新增成功后才关闭抽屉，并以服务端 id 落入已提交配置", async () => {
    const client = createClient();
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client, notifier });
    await ws.load();
    draftKey(ws, "tvly-new");

    await expect(ws.applyKeyDraft()).resolves.toBe(true);

    expect(ws.keyDrawerVisible.value).toBe(false);
    expect(ws.keyEditingIndex.value).toBe(-1);
    expect(ws.config.keys).toHaveLength(3);
    expect(ws.config.keys[2].key).toBe("tvly-new");
    expect(ws.config.keys[2].id).toBe("server-key-2");
    expect(notifier.success).toHaveBeenCalledWith("Web Search 配置已生效");

    const payload = vi.mocked(client.saveConfig).mock.calls[0][0] as WebSearchSavePayload;
    expect(payload.keys).toHaveLength(3);
    expect(payload.keys[2].id).toBeUndefined();
  });

  it("新增失败：已提交 keys 不变、抽屉保留草稿并提示，不产生幽灵行", async () => {
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client: failingClient(), notifier });
    await ws.load();
    const beforeIds = ws.config.keys.map((key) => key.id);
    draftKey(ws, "tvly-new");

    await expect(ws.applyKeyDraft()).resolves.toBe(false);

    expect(ws.config.keys.map((key) => key.id)).toEqual(beforeIds);
    expect(ws.keyDrawerVisible.value).toBe(true);
    expect(ws.keyEditingIndex.value).toBe(-1);
    expect(ws.keyDraft.key).toBe("tvly-new");
    expect(ws.keyDraft.provider).toBe("tavily");
    expect(notifier.error).toHaveBeenCalledWith(SAVE_FAILED);
    expect(notifier.success).not.toHaveBeenCalled();
  });

  it("校验失败不发起保存请求，抽屉保留", async () => {
    const client = createClient();
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client, notifier });
    await ws.load();
    ws.openKeyDrawer();
    ws.keyDraft.key = "   ";

    await expect(ws.applyKeyDraft()).resolves.toBe(false);

    expect(client.saveConfig).not.toHaveBeenCalled();
    expect(ws.keyDrawerVisible.value).toBe(true);
    expect(notifier.error).toHaveBeenCalledWith("Web Search Key 不能为空");
  });

  it("编辑 Key 成功后整行替换", async () => {
    const client = createClient();
    const ws = useWebSearchConfig({ client, notifier: createNotifier() });
    await ws.load();
    ws.openKeyDrawer(ws.config.keys[0], 0);
    expect(ws.keyEditingIndex.value).toBe(0);
    ws.keyDraft.key = "tvly-edited";

    await expect(ws.applyKeyDraft()).resolves.toBe(true);

    expect(ws.config.keys).toHaveLength(2);
    expect(ws.config.keys[0].id).toBe("key-1");
    expect(ws.config.keys[0].key).toBe("tvly-edited");
    expect(ws.keyDrawerVisible.value).toBe(false);
  });

  it("编辑目标已被刷新删除时拒绝提交，不覆盖其它 Key", async () => {
    const client = createClient();
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client, notifier });
    await ws.load();
    const target = ws.config.keys[0];
    ws.openKeyDrawer(target, 0);
    ws.keyDraft.key = "tvly-edited";

    // 抽屉打开期间列表刷新，只剩另一个 Key。
    const serverKeys = configDto().keys as Array<Record<string, unknown>>;
    vi.mocked(client.readConfig).mockResolvedValueOnce(
      configDto({ keys: [serverKeys[1]] }),
    );
    await ws.load();
    expect(ws.config.keys.map((key) => key.id)).toEqual(["key-2"]);

    await expect(ws.applyKeyDraft()).resolves.toBe(false);

    expect(client.saveConfig).not.toHaveBeenCalled();
    expect(ws.keyDrawerVisible.value).toBe(true);
    expect(ws.keyDraft.key).toBe("tvly-edited");
    expect(ws.config.keys.map((key) => key.id)).toEqual(["key-2"]);
    expect(notifier.error).toHaveBeenCalledWith(
      "要编辑的 Key 已不存在（可能已被其他操作删除），请刷新后重试",
    );
  });

  it("删除失败：行仍显示已提交配置（无幽灵行）", async () => {
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client: failingClient(), notifier });
    await ws.load();
    const before = ws.config.keys.map((key) => key.key);

    await expect(ws.deleteKey(0)).resolves.toBe(false);

    expect(ws.config.keys.map((key) => key.key)).toEqual(before);
    expect(ws.config.keys[0].id).toBe("key-1");
    expect(notifier.error).toHaveBeenCalledWith(SAVE_FAILED);
  });

  it("删除成功：提交剩余 keys，并以服务端响应回填", async () => {
    const client = createClient();
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client, notifier });
    await ws.load();

    await expect(ws.deleteKey(0)).resolves.toBe(true);

    const payload = vi.mocked(client.saveConfig).mock.calls[0][0] as WebSearchSavePayload;
    expect(payload.keys).toHaveLength(1);
    expect(payload.keys[0].id).toBe("key-2");
    expect(ws.config.keys.map((key) => key.id)).toEqual(["key-2"]);
    expect(notifier.success).toHaveBeenCalledWith("Web Search 配置已生效");
  });
});

describe("Key 抽屉脏状态", () => {
  it("打开抽屉但未修改时不脏（新增/编辑都一样）", async () => {
    const ws = useWebSearchConfig({ client: createClient(), notifier: createNotifier() });
    expect(ws.keyDraftDirty.value).toBe(false);
    await ws.load();

    ws.openKeyDrawer();
    expect(ws.keyDrawerVisible.value).toBe(true);
    expect(ws.keyDraftDirty.value).toBe(false);

    ws.closeKeyDrawer();
    ws.openKeyDrawer(ws.config.keys[0], 0);
    expect(ws.keyDraftDirty.value).toBe(false);
  });

  it("编辑已打开草稿的字段后变脏", async () => {
    const ws = useWebSearchConfig({ client: createClient(), notifier: createNotifier() });
    await ws.load();
    ws.openKeyDrawer(ws.config.keys[0], 0);

    ws.keyDraft.key = "tvly-edited";
    expect(ws.keyDraftDirty.value).toBe(true);

    ws.keyDraft.key = "tvly-first";
    expect(ws.keyDraftDirty.value).toBe(false);
  });

  it("新增抽屉输入 Key 后变脏，未输入为空时不算脏", async () => {
    const ws = useWebSearchConfig({ client: createClient(), notifier: createNotifier() });
    await ws.load();
    ws.openKeyDrawer();
    expect(ws.keyDraftDirty.value).toBe(false);

    ws.keyDraft.key = "tvly-new";
    expect(ws.keyDraftDirty.value).toBe(true);
  });

  it("保存成功后关闭抽屉并重置脏状态", async () => {
    const ws = useWebSearchConfig({ client: createClient(), notifier: createNotifier() });
    await ws.load();
    ws.openKeyDrawer();
    ws.keyDraft.provider = "tavily";
    ws.keyDraft.key = "tvly-new";
    ws.keyDraft.usage_limit = 500;
    expect(ws.keyDraftDirty.value).toBe(true);

    await expect(ws.applyKeyDraft()).resolves.toBe(true);

    expect(ws.keyDrawerVisible.value).toBe(false);
    expect(ws.keyDraftDirty.value).toBe(false);
  });

  it("关闭抽屉后重置脏状态，重新打开仍不脏", async () => {
    const ws = useWebSearchConfig({ client: createClient(), notifier: createNotifier() });
    await ws.load();
    ws.openKeyDrawer(ws.config.keys[1], 1);
    ws.keyDraft.enabled = false;
    expect(ws.keyDraftDirty.value).toBe(true);

    ws.closeKeyDrawer();
    expect(ws.keyDraftDirty.value).toBe(false);

    ws.openKeyDrawer(ws.config.keys[1], 1);
    expect(ws.keyDraftDirty.value).toBe(false);
  });
});

describe("导入导出", () => {
  it("导入成功回填已提交配置", async () => {
    const client = createClient({
      importConfig: vi.fn(async () => configDto({ mode: "disabled", keys: [] })),
    });
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client, notifier });
    await ws.load();
    const file = {
      text: vi.fn(async () => '{"mode":"disabled","keys":[{"provider":"tavily","key":"k"}]}'),
    };

    await expect(ws.importFile(file)).resolves.toBe(true);

    const payload = vi.mocked(client.importConfig).mock.calls[0][0];
    expect(payload.mode).toBe("disabled");
    expect(payload.key_usage_limit).toBe(500);
    expect(ws.config.mode).toBe("disabled");
    expect(ws.config.keys).toHaveLength(0);
    expect(notifier.success).toHaveBeenCalledWith("Web Search 配置导入成功");
  });

  it("导入失败不改动已提交配置", async () => {
    const client = createClient({
      importConfig: vi.fn(async () => {
        throw new Error("导入失败");
      }),
    });
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client, notifier });
    await ws.load();
    const snapshot = JSON.parse(JSON.stringify(ws.config));

    const ok = await ws.importFile({ text: async () => '{"mode":"simulate","keys":[]}' });

    expect(ok).toBe(false);
    expect(JSON.parse(JSON.stringify(ws.config))).toEqual(snapshot);
    expect(notifier.error).toHaveBeenCalledWith("导入失败");
    expect(notifier.success).not.toHaveBeenCalled();
  });

  it("导入文件格式错误：不请求接口并提示中文文案", async () => {
    const client = createClient();
    const notifier = createNotifier();
    const ws = useWebSearchConfig({ client, notifier });
    await ws.load();
    const snapshot = JSON.parse(JSON.stringify(ws.config));

    const ok = await ws.importFile({ text: async () => '{"mode":"simulate"}' });

    expect(ok).toBe(false);
    expect(client.importConfig).not.toHaveBeenCalled();
    expect(JSON.parse(JSON.stringify(ws.config))).toEqual(snapshot);
    expect(notifier.error).toHaveBeenCalledWith("导入文件格式不正确：缺少 keys 数组");
  });
});

describe("测试 Key", () => {
  it("测试成功用服务端快照更新用量并保留明文", async () => {
    const client = createClient();
    const ws = useWebSearchConfig({ client, notifier: createNotifier() });
    await ws.load();

    const result = await ws.testKey(ws.config.keys[0]);

    expect(result?.ok).toBe(true);
    expect(ws.testResult.value?.key?.usage_count).toBe(3);
    expect(ws.config.keys[0].usage_count).toBe(3);
    expect(ws.config.keys[0].key).toBe("tvly-first");
    expect(ws.testingId.value).toBeNull();
    expect(vi.mocked(client.testKey).mock.calls[0][0]).toBe("key-1");
  });

  it("测试失败设置错误结果且已提交配置不变", async () => {
    const client = createClient({
      testKey: vi.fn(async () => {
        throw new Error("测试请求失败");
      }),
    });
    const ws = useWebSearchConfig({ client, notifier: createNotifier() });
    await ws.load();
    const snapshot = JSON.parse(JSON.stringify(ws.config));

    const result = await ws.testKey(ws.config.keys[0]);

    expect(result?.ok).toBe(false);
    expect(ws.testResult.value?.error).toBe("测试请求失败");
    expect(JSON.parse(JSON.stringify(ws.config))).toEqual(snapshot);
    expect(ws.testingId.value).toBeNull();
  });

  it("旧的测试响应不覆盖新测试结果（代次守卫）", async () => {
    let resolveFirst!: (value: WebSearchTestKeyResponsePayload) => void;
    const first = new Promise<WebSearchTestKeyResponsePayload>((resolve) => {
      resolveFirst = resolve;
    });
    let calls = 0;
    const client = createClient({
      testKey: vi.fn(() => {
        calls += 1;
        return calls === 1 ? first : Promise.resolve(testKeyPayload({ key: { id: "key-1", usage_count: 9 } }));
      }),
    });
    const ws = useWebSearchConfig({ client, notifier: createNotifier() });
    await ws.load();

    const older = ws.testKey(ws.config.keys[0]);
    await ws.testKey(ws.config.keys[0]);
    expect(ws.config.keys[0].usage_count).toBe(9);
    resolveFirst(testKeyPayload({ key: { id: "key-1", usage_count: 4 } }));
    await older;
    expect(ws.config.keys[0].usage_count).toBe(9);
    expect(ws.testResult.value?.key?.usage_count).toBe(9);
  });
});

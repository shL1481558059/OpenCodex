import { describe, expect, it, vi } from "vitest";
import { useChannelPricing, type ChannelPricingApi } from "./useChannelPricing";
import type { Channel, ChannelModelInfoItem } from "../api/channels";

function channel(overrides: Partial<Channel> = {}): Channel {
  return {
    owner_username: "alice",
    id: "c1",
    name: "渠道一",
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
    ...overrides,
  };
}

function row(): ChannelModelInfoItem {
  return {
    request_model: "gpt-4o",
    upstream_model: "gpt-4o",
    global_model: {
      model_key: "gpt-4o",
      display_name: "GPT-4o",
      provider_code: "openai",
      catalog: { context_window: 128000 },
    },
  };
}

function createApi(overrides: Partial<ChannelPricingApi> = {}): ChannelPricingApi {
  return {
    getChannelModelInfos: vi.fn(async () => ({ models: [row()] })),
    listModelProviders: vi.fn(async () => ({ providers: [{ code: "openai", name: "OpenAI" }] })),
    upsertChannelModelInfo: vi.fn(async () => ({})),
    restoreChannelModelInfo: vi.fn(async () => ({})),
    ...overrides,
  };
}

async function openEditorWithApi(api: ChannelPricingApi) {
  const pricing = useChannelPricing({ api });
  await pricing.open(channel());
  pricing.openEditor(row());
  return pricing;
}

describe("useChannelPricing 编辑弹窗 dirty", () => {
  it("渠道关系字段初始化缺失，打开编辑后由原工厂填入", async () => {
    const pricing = useChannelPricing({ api: createApi() });
    expect(pricing.draft.request_model).toBeUndefined();
    expect(pricing.draft.upstream_model).toBeUndefined();
    await pricing.open(channel());
    pricing.openEditor({ ...row(), upstream_model: "upstream-model" });
    expect(pricing.draft.request_model).toBe("gpt-4o");
    expect(pricing.draft.upstream_model).toBe("upstream-model");
    expect(pricing.editorDirty.value).toBe(false);
  });

  it("打开编辑器时快照与当前一致，不脏", async () => {
    const pricing = await openEditorWithApi(createApi());

    expect(pricing.editorVisible.value).toBe(true);
    expect(pricing.editorDirty.value).toBe(false);
  });

  it("修改模型草稿或 Catalog 文本后变脏", async () => {
    const pricing = await openEditorWithApi(createApi());

    pricing.draft.display_name = "gpt-4o-custom";
    expect(pricing.editorDirty.value).toBe(true);

    // 改回打开时的值不算脏。
    pricing.draft.display_name = "GPT-4o";
    expect(pricing.editorDirty.value).toBe(false);

    pricing.draft.capabilities.supports_image = true;
    expect(pricing.editorDirty.value).toBe(true);
    pricing.draft.capabilities.supports_image = false;
    expect(pricing.editorDirty.value).toBe(false);

    pricing.catalogText.value = JSON.stringify({ context_window: 64000 });
    expect(pricing.editorDirty.value).toBe(true);
  });

  it("保存成功后关闭编辑器并复位脏状态", async () => {
    const pricing = await openEditorWithApi(createApi());
    pricing.draft.display_name = "gpt-4o-custom";

    await pricing.save();

    expect(pricing.editorVisible.value).toBe(false);
    expect(pricing.editorDirty.value).toBe(false);
  });

  it("保存失败时保持打开与脏状态", async () => {
    const api = createApi({
      upsertChannelModelInfo: vi.fn(async () => {
        throw new Error("保存失败");
      }),
    });
    const pricing = await openEditorWithApi(api);
    pricing.draft.display_name = "gpt-4o-custom";

    await expect(pricing.save()).rejects.toThrow("保存失败");

    expect(pricing.editorVisible.value).toBe(true);
    expect(pricing.editorDirty.value).toBe(true);
  });

  it("重新打开另一个模型行时基于新快照重新判定", async () => {
    const pricing = await openEditorWithApi(createApi());
    pricing.draft.display_name = "gpt-4o-custom";
    expect(pricing.editorDirty.value).toBe(true);

    pricing.openEditor({ ...row(), request_model: "gpt-4o-mini" });

    expect(pricing.editorDirty.value).toBe(false);
    expect(pricing.editorVisible.value).toBe(true);
  });

  it("主动关闭编辑器会清空脏状态", async () => {
    const pricing = await openEditorWithApi(createApi());
    pricing.draft.display_name = "gpt-4o-custom";
    expect(pricing.editorDirty.value).toBe(true);

    pricing.closeEditor();

    expect(pricing.editorVisible.value).toBe(false);
    expect(pricing.editorDirty.value).toBe(false);
  });
});

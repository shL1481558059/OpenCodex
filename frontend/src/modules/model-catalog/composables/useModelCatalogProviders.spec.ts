import { describe, expect, it, vi, beforeEach } from "vitest";
import { effectScope, nextTick } from "vue";

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  info: vi.fn(),
  warning: vi.fn(),
}));
vi.mock("element-plus/es/components/message/index.mjs", () => ({ ElMessage: messageMock }));

const apiMock = vi.hoisted(() => ({
  listModelProviders: vi.fn(),
  createModelProvider: vi.fn(),
  updateModelProvider: vi.fn(),
  deleteModelProvider: vi.fn(),
}));
vi.mock("../api/modelCatalog", () => apiMock);

import { useModelCatalogProviders } from "./useModelCatalogProviders";
import type { ModelProvider } from "../api/modelCatalog";

const provider: ModelProvider = {
  id: "provider-openai",
  code: "openai",
  name: "OpenAI",
  enabled: true,
  sort_order: 10,
  source: "builtin",
};

function setupProviders() {
  const scope = effectScope();
  const api = scope.run(() => useModelCatalogProviders());
  if (!api) throw new Error("composable did not initialize");
  return { api, scope };
}

beforeEach(() => {
  Object.values(messageMock).forEach((fn) => fn.mockClear());
  Object.values(apiMock).forEach((fn) => fn.mockReset());
  apiMock.listModelProviders.mockResolvedValue({ providers: [provider] });
});

describe("useModelCatalogProviders 草稿脏状态", () => {
  it("新增供应商弹窗打开但未修改时不脏", () => {
    const { api } = setupProviders();
    api.openCreateDialog(false);
    expect(api.providerDialogVisible.value).toBe(true);
    expect(api.providerDraftDirty.value).toBe(false);
  });

  it("修改供应商字段后变脏，改回原值后不脏", () => {
    const { api } = setupProviders();
    api.openCreateDialog(false);

    api.providerDraft.code = "custom-ai";
    expect(api.providerDraftDirty.value).toBe(true);

    api.providerDraft.code = "";
    expect(api.providerDraftDirty.value).toBe(false);
  });

  it("编辑供应商弹窗打开时不脏，改排序后变脏", () => {
    const { api } = setupProviders();
    api.openEditDialog(provider);

    expect(api.providerDialogVisible.value).toBe(true);
    expect(api.providerDraftDirty.value).toBe(false);

    api.providerDraft.sort_order = 99;
    expect(api.providerDraftDirty.value).toBe(true);
  });

  it("保存成功后关闭弹窗并重置脏状态", async () => {
    const { api } = setupProviders();
    apiMock.createModelProvider.mockResolvedValue({
      provider: { ...provider, id: "provider-new", code: "custom-ai", name: "Custom AI" },
    });

    api.openCreateDialog(false);
    api.providerDraft.code = "custom-ai";
    api.providerDraft.name = "Custom AI";
    expect(api.providerDraftDirty.value).toBe(true);

    const result = await api.submit();
    await nextTick();

    expect(result).toMatchObject({ created: true, code: "custom-ai" });
    expect(api.providerDialogVisible.value).toBe(false);
    expect(api.providerDraftDirty.value).toBe(false);
  });

  it("保存失败保持弹窗与脏状态", async () => {
    const { api } = setupProviders();
    apiMock.createModelProvider.mockRejectedValue(new Error("保存失败"));

    api.openCreateDialog(false);
    api.providerDraft.code = "custom-ai";
    api.providerDraft.name = "Custom AI";

    await expect(api.submit()).resolves.toBeNull();

    expect(api.providerDialogVisible.value).toBe(true);
    expect(api.providerDraftDirty.value).toBe(true);
    expect(messageMock.error).toHaveBeenCalledWith("保存失败");
  });

  it("取消关闭弹窗后重置脏状态", async () => {
    const { api } = setupProviders();
    api.openEditDialog(provider);
    api.providerDraft.name = "改了但放弃";
    expect(api.providerDraftDirty.value).toBe(true);

    api.providerDialogVisible.value = false;
    await nextTick();

    expect(api.providerDraftDirty.value).toBe(false);
  });
});

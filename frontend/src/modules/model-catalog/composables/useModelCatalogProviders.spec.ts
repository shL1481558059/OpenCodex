import { describe, expect, it, vi, beforeEach } from "vitest";
import { effectScope, nextTick } from "vue";
import { flushPromises } from "@vue/test-utils";

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  info: vi.fn(),
  warning: vi.fn(),
}));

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
  const api = scope.run(() => useModelCatalogProviders({
    onSuccess: messageMock.success,
    onError: messageMock.error,
  }));
  if (!api) throw new Error("composable did not initialize");
  return { api, scope };
}

beforeEach(() => {
  Object.values(messageMock).forEach((fn) => fn.mockClear());
  Object.values(apiMock).forEach((fn) => fn.mockReset());
  apiMock.listModelProviders.mockResolvedValue({ providers: [provider] });
});

describe("useModelCatalogProviders 草稿脏状态", () => {
  it("加载失败在 loading 清理前提示一次，并保留已加载列表", async () => {
    const { api, scope } = setupProviders();
    await api.load();
    apiMock.listModelProviders.mockRejectedValueOnce(new Error("providers failed"));
    messageMock.error.mockImplementationOnce(() => {
      expect(api.providersLoading.value).toBe(true);
      expect(api.providersLoadFailed.value).toBe(true);
    });
    await expect(api.load()).resolves.toBe(false);
    expect(messageMock.error).toHaveBeenCalledOnce();
    expect(messageMock.error).toHaveBeenCalledWith("providers failed");
    expect(api.providers.value).toEqual([provider]);
    expect(api.providersLoading.value).toBe(false);
    scope.stop();
  });

  it("旧加载错误不提示或覆盖新一轮状态", async () => {
    const { api, scope } = setupProviders();
    let reject!: (error: Error) => void;
    apiMock.listModelProviders.mockReturnValueOnce(new Promise((_resolve, failed) => { reject = failed; }));
    const stale = api.load();
    await api.load();
    reject(new Error("stale failure"));
    await stale;
    expect(messageMock.error).not.toHaveBeenCalled();
    expect(api.providersLoadFailed.value).toBe(false);
    expect(api.providers.value).toEqual([provider]);
    scope.stop();
  });

  it("更新先关闭再重载，重载完成后只提示一次成功", async () => {
    const { api, scope } = setupProviders();
    let resolve!: (result: { providers: ModelProvider[] }) => void;
    apiMock.updateModelProvider.mockResolvedValueOnce({});
    apiMock.listModelProviders.mockReturnValueOnce(new Promise(done => { resolve = done; }));
    api.openEditDialog(provider);
    api.providerDraft.name = "Changed";
    const pending = api.submit();
    await flushPromises();
    expect(api.providerDialogVisible.value).toBe(false);
    expect(api.providerSaving.value).toBe(true);
    expect(messageMock.success).not.toHaveBeenCalled();
    resolve({ providers: [provider] });
    await expect(pending).resolves.toMatchObject({ created: false, code: "openai" });
    expect(messageMock.success).toHaveBeenCalledOnce();
    expect(messageMock.success).toHaveBeenCalledWith("供应商已更新");
    expect(api.providerSaving.value).toBe(false);
    scope.stop();
  });

  it("新增后的重载失败不发成功提示，保持已经关闭的弹窗", async () => {
    const { api, scope } = setupProviders();
    apiMock.createModelProvider.mockResolvedValueOnce({ provider });
    apiMock.listModelProviders.mockRejectedValueOnce(new Error("reload failed"));
    api.openCreateDialog();
    api.providerDraft.code = "openai";
    api.providerDraft.name = "OpenAI";
    await expect(api.submit()).resolves.toBeNull();
    expect(api.providerDialogVisible.value).toBe(false);
    expect(messageMock.error).toHaveBeenCalledWith("reload failed");
    expect(messageMock.success).not.toHaveBeenCalled();
    scope.stop();
  });

  it("删除失败提示一次，AbortError 不新增提示", async () => {
    const { api, scope } = setupProviders();
    apiMock.deleteModelProvider.mockRejectedValueOnce(new Error("remove failed"));
    await expect(api.remove(provider)).resolves.toBe(false);
    expect(messageMock.error).toHaveBeenCalledWith("remove failed");
    apiMock.deleteModelProvider.mockRejectedValueOnce(new DOMException("aborted", "AbortError"));
    await expect(api.remove(provider)).resolves.toBe(false);
    expect(messageMock.error).toHaveBeenCalledOnce();
    scope.stop();
  });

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

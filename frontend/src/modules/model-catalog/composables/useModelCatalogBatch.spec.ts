import { beforeEach, describe, expect, it, vi } from "vitest";
import { computed, ref } from "vue";
import type { ModelInfo } from "../api/modelCatalog";

const mocks = vi.hoisted(() => ({
  success: vi.fn(), warning: vi.fn(), error: vi.fn(), confirm: vi.fn(), api: vi.fn(),
}));
vi.mock("../api/modelCatalog", () => ({ batchModelInfos: mocks.api }));

import { useModelCatalogBatch } from "./useModelCatalogBatch";

function model(id: string, enabled = true): ModelInfo {
  return {
    id, enabled, provider_code: "openai", provider_name: "OpenAI", model_key: id,
    display_name: id, match_type: "exact", match_pattern: id, match_patterns: [id],
    catalog: {}, capabilities: {}, pricing: null,
  };
}

function deferred() {
  let resolve!: (value: unknown) => void;
  const promise = new Promise(done => { resolve = done; });
  return { promise, resolve };
}

function setup(values = [model("one")]) {
  const selected = ref(values);
  const clearSelection = vi.fn(() => { selected.value = []; });
  const refreshModels = vi.fn(async () => undefined);
  const api = useModelCatalogBatch({
    selectedModels: computed(() => selected.value),
    selectedIds: () => selected.value.map(row => row.id),
    clearSelection,
    refreshModels,
    onSuccess: mocks.success,
    onWarning: mocks.warning,
    onError: mocks.error,
    confirmDelete: (count) => mocks.confirm(count),
  });
  return { api, selected, clearSelection, refreshModels };
}

beforeEach(() => {
  Object.values(mocks).forEach(mock => mock.mockReset());
  mocks.api.mockResolvedValue({ updated_ids: [], deleted_ids: [], errors: [] });
  mocks.confirm.mockResolvedValue({ action: "confirm" });
});

describe("useModelCatalogBatch 提示与命令契约", () => {
  it("初始化不请求，空选择或已有动作时不重复提交", async () => {
    const { api, selected } = setup([]);
    expect(api.batchAction.value).toBe("");
    await api.batchEnable();
    expect(mocks.api).not.toHaveBeenCalled();
    selected.value = [model("one")];
    const pending = deferred();
    mocks.api.mockReturnValueOnce(pending.promise);
    const first = api.batchEnable();
    expect(api.batchAction.value).toBe("enable");
    await api.batchDisable();
    expect(mocks.api).toHaveBeenCalledOnce();
    pending.resolve({ updated_ids: [], deleted_ids: [], errors: [] });
    await first;
    expect(api.batchAction.value).toBe("");
  });

  it.each([["enable", "启用"], ["disable", "停用"]] as const)("%s 成功/部分错误先提示，再清空选择和刷新", async (action, label) => {
    const { api, selected, clearSelection, refreshModels } = setup();
    mocks.api.mockResolvedValueOnce({ updated_ids: ["one", "two"], deleted_ids: [], errors: ["部分失败", "另一错误"] });
    mocks.success.mockImplementation(() => {
      expect(api.batchAction.value).toBe(action);
      expect(selected.value).toHaveLength(1);
      expect(clearSelection).not.toHaveBeenCalled();
    });
    await api.runBatch(action);
    expect(mocks.api).toHaveBeenCalledWith(action, ["one"]);
    expect(mocks.success).toHaveBeenCalledWith(`已${label} 2 个模型`);
    expect(mocks.warning).toHaveBeenCalledWith("部分失败；另一错误");
    expect(mocks.success.mock.invocationCallOrder[0]).toBeLessThan(mocks.warning.mock.invocationCallOrder[0]);
    expect(mocks.warning.mock.invocationCallOrder[0]).toBeLessThan(clearSelection.mock.invocationCallOrder[0]);
    expect(clearSelection.mock.invocationCallOrder[0]).toBeLessThan(refreshModels.mock.invocationCallOrder[0]);
    expect(selected.value).toEqual([]);
    expect(api.batchAction.value).toBe("");
  });

  it("包含启用模型时先警告，既不确认也不请求", async () => {
    const { api } = setup([model("enabled"), model("disabled", false)]);
    await api.batchDelete();
    expect(mocks.warning).toHaveBeenCalledWith("批量删除仅支持停用状态模型，其中 1 个启用模型请先停用");
    expect(mocks.confirm).not.toHaveBeenCalled();
    expect(mocks.api).not.toHaveBeenCalled();
  });

  it("取消删除确认不请求、不提示错误，也不清空选择", async () => {
    const { api, selected, clearSelection } = setup([model("one", false)]);
    mocks.confirm.mockRejectedValueOnce(new Error("cancel"));
    await api.batchDelete();
    expect(mocks.confirm).toHaveBeenCalledWith(1);
    expect(mocks.api).not.toHaveBeenCalled();
    expect(mocks.error).not.toHaveBeenCalled();
    expect(clearSelection).not.toHaveBeenCalled();
    expect(selected.value[0].id).toBe("one");
  });

  it("删除确认使用原计数，确认期间选择变化仍提交此前 ID 快照", async () => {
    const { api, selected } = setup([model("one", false)]);
    const confirmation = deferred();
    mocks.confirm.mockReturnValueOnce(confirmation.promise);
    mocks.api.mockResolvedValueOnce({ updated_ids: [], deleted_ids: ["one"], errors: [] });
    const pending = api.batchDelete();
    selected.value = [model("other", false)];
    confirmation.resolve({ action: "confirm" });
    await pending;
    expect(mocks.api).toHaveBeenCalledWith("delete", ["one"]);
    expect(mocks.success).toHaveBeenCalledWith("已删除 1 个模型");
    expect(api.batchAction.value).toBe("");
  });

  it("请求失败保留选择并原样提示，动作清理后可以重试", async () => {
    const { api, selected, clearSelection, refreshModels } = setup();
    mocks.api.mockRejectedValueOnce(new Error("batch failed"));
    await api.batchEnable();
    expect(mocks.error).toHaveBeenCalledWith("batch failed");
    expect(clearSelection).not.toHaveBeenCalled();
    expect(refreshModels).not.toHaveBeenCalled();
    expect(selected.value[0].id).toBe("one");
    expect(api.batchAction.value).toBe("");
    await api.batchEnable();
    expect(clearSelection).toHaveBeenCalledOnce();
    expect(refreshModels).toHaveBeenCalledOnce();
  });

  it("AbortError 不提示、不清空选择，但仍清理动作", async () => {
    const { api, selected } = setup();
    mocks.api.mockRejectedValueOnce(new DOMException("aborted", "AbortError"));
    await api.batchEnable();
    expect(mocks.error).not.toHaveBeenCalled();
    expect(mocks.success).not.toHaveBeenCalled();
    expect(selected.value).toHaveLength(1);
    expect(api.batchAction.value).toBe("");
  });

  it("刷新失败时保留已发成功提示和清空顺序，再提示错误", async () => {
    const { api, clearSelection, refreshModels } = setup();
    refreshModels.mockRejectedValueOnce(new Error("refresh failed"));
    await api.batchEnable();
    expect(mocks.success).toHaveBeenCalledWith("已启用 0 个模型");
    expect(clearSelection).toHaveBeenCalledOnce();
    expect(mocks.error).toHaveBeenCalledWith("refresh failed");
    expect(mocks.success.mock.invocationCallOrder[0]).toBeLessThan(mocks.error.mock.invocationCallOrder[0]);
    expect(api.batchAction.value).toBe("");
  });
});

import { describe, expect, it, vi, beforeEach } from "vitest";
import { effectScope, nextTick, ref } from "vue";

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  info: vi.fn(),
  warning: vi.fn(),
}));

const apiMock = vi.hoisted(() => ({
  createModelInfo: vi.fn(),
  updateModelInfo: vi.fn(),
  deleteModelInfo: vi.fn(),
  listModelInfos: vi.fn(),
  batchModelInfos: vi.fn(),
}));
vi.mock("../api/modelCatalog", () => apiMock);

import { useModelCatalogEditor, type UseModelCatalogEditorOptions } from "./useModelCatalogEditor";
import type { ModelInfo, ModelInfoResponsePayload } from "../api/modelCatalog";

const row: ModelInfo = {
  id: "model-a",
  provider_code: "openai",
  provider_name: "OpenAI",
  model_key: "gpt-test-01",
  display_name: "GPT Test 01",
  match_type: "exact",
  match_pattern: "gpt-test-01",
  match_patterns: ["gpt-test-01"],
  catalog: { context_window: 128000 },
  capabilities: { supports_image: true, context_window: 128000 },
  enabled: true,
  pricing: null,
};

const otherRow: ModelInfo = { ...row, id: "model-b", model_key: "gpt-test-02", display_name: "GPT Test 02" };

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (error: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

function setupEditor(overrides: Partial<UseModelCatalogEditorOptions> = {}) {
  const refreshModels = vi.fn(async () => {});
  const applyServerModel = vi.fn();
  const openProviderDialog = vi.fn();
  const scope = effectScope();
  const editor = scope.run(() =>
    useModelCatalogEditor({
      providers: ref([{ code: "openai", name: "OpenAI" }]),
      providersLoading: ref(false),
      providersLoadFailed: ref(false),
      activeProvider: ref("all"),
      openProviderDialog,
      refreshModels,
      applyServerModel,
      onInfo: messageMock.info,
      onWarning: messageMock.warning,
      onError: messageMock.error,
      onSuccess: messageMock.success,
      ...overrides,
    }),
  );
  if (!editor) throw new Error("composable did not initialize");
  return { editor, scope, refreshModels, applyServerModel, openProviderDialog };
}

function savedPayload(model: ModelInfo): ModelInfoResponsePayload {
  return { model };
}

beforeEach(() => {
  Object.values(messageMock).forEach((fn) => fn.mockClear());
  Object.values(apiMock).forEach((fn) => fn.mockClear());
});

describe("useModelCatalogEditor 打开与复制", () => {
  it("供应商加载与加载失败门控各提示一次，不打开草稿", () => {
    const providersLoading = ref(true);
    const providersLoadFailed = ref(false);
    const { editor, scope } = setupEditor({ providersLoading, providersLoadFailed });
    editor.openModelDialog();
    expect(messageMock.info).toHaveBeenCalledWith("供应商正在加载，请稍后");
    providersLoading.value = false;
    providersLoadFailed.value = true;
    editor.openModelDialog();
    expect(messageMock.error).toHaveBeenCalledWith("供应商加载失败，请先刷新");
    expect(messageMock.info).toHaveBeenCalledOnce();
    expect(messageMock.error).toHaveBeenCalledOnce();
    expect(editor.modelDialogVisible.value).toBe(false);
    scope.stop();
  });

  it("保存后刷新失败保留已关闭/行回填，只提示错误", async () => {
    const { editor, scope, refreshModels, applyServerModel } = setupEditor();
    apiMock.updateModelInfo.mockResolvedValueOnce(savedPayload(row));
    refreshModels.mockRejectedValueOnce(new Error("refresh failed"));
    editor.openModelDialog(row);
    await expect(editor.saveModel()).resolves.toBe(false);
    expect(editor.modelDialogVisible.value).toBe(false);
    expect(applyServerModel).toHaveBeenCalledWith(row);
    expect(messageMock.error).toHaveBeenCalledWith("refresh failed");
    expect(messageMock.success).not.toHaveBeenCalled();
    expect(editor.modelSaving.value).toBe(false);
    scope.stop();
  });

  it.each(["success", "failure"] as const)("卸载后保存 %s 保持原提示与副作用差异", async outcome => {
    const { editor, scope, refreshModels, applyServerModel } = setupEditor();
    const pending = deferred<ModelInfoResponsePayload>();
    apiMock.updateModelInfo.mockReturnValueOnce(pending.promise);
    editor.openModelDialog(row);
    const saving = editor.saveModel();
    scope.stop();
    if (outcome === "success") pending.resolve(savedPayload(row));
    else pending.reject(new Error("disposed failure"));
    await expect(saving).resolves.toBe(false);
    expect(refreshModels).not.toHaveBeenCalled();
    expect(applyServerModel).not.toHaveBeenCalled();
    expect(messageMock.success).not.toHaveBeenCalled();
    if (outcome === "failure") expect(messageMock.error).toHaveBeenCalledWith("disposed failure");
    else expect(messageMock.error).not.toHaveBeenCalled();
  });

  it("新增模型默认选中当前供应商并填充草稿", () => {
    const { editor, openProviderDialog } = setupEditor();
    editor.openModelDialog(null);
    expect(editor.modelDialogVisible.value).toBe(true);
    expect(editor.modelDraft.provider_code).toBe("openai");
    expect(editor.modelDraft.match_type).toBe("exact");
    expect(openProviderDialog).not.toHaveBeenCalled();
  });

  it("没有供应商时提示并转去新增供应商", () => {
    const scope = effectScope();
    const openProviderDialog = vi.fn();
    const editor = scope.run(() =>
      useModelCatalogEditor({
        providers: ref([]),
        providersLoading: ref(false),
        providersLoadFailed: ref(false),
        activeProvider: ref("all"),
        openProviderDialog,
        refreshModels: vi.fn(async () => {}),
        applyServerModel: vi.fn(),
        onInfo: messageMock.info,
        onWarning: messageMock.warning,
        onError: messageMock.error,
        onSuccess: messageMock.success,
      }),
    )!;
    editor.openModelDialog(null);
    expect(messageMock.warning).toHaveBeenCalledWith("请先新增供应商");
    expect(openProviderDialog).toHaveBeenCalledWith(true);
    expect(editor.modelDialogVisible.value).toBe(false);
  });

  it("复制模型清空 id 并追加 -copy 后缀", () => {
    const { editor } = setupEditor();
    editor.copyModel(row);
    expect(editor.modelDialogVisible.value).toBe(true);
    expect(editor.modelDraft.id).toBeNull();
    expect(editor.modelDraft.model_key).toBe("gpt-test-01-copy");
  });
});

describe("useModelCatalogEditor 保存竞态", () => {
  it("保存成功：用服务端返回回填、关闭弹窗并刷新列表", async () => {
    const { editor, refreshModels, applyServerModel } = setupEditor();
    const serverModel = { ...row, display_name: "服务端名称" };
    apiMock.updateModelInfo.mockResolvedValue(savedPayload(serverModel));

    editor.openModelDialog(row);
    editor.modelDraft.display_name = "本地修改";
    const saved = await editor.saveModel();

    expect(apiMock.updateModelInfo).toHaveBeenCalledTimes(1);
    expect(apiMock.updateModelInfo.mock.calls[0][0]).toBe("model-a");
    expect(saved).toBe(true);
    expect(editor.modelDialogVisible.value).toBe(false);
    expect(applyServerModel).toHaveBeenCalledWith(serverModel);
    expect(editor.modelDraft.display_name).toBe("服务端名称");
    expect(refreshModels).toHaveBeenCalledTimes(1);
    expect(messageMock.success).toHaveBeenCalledWith("模型信息已保存");
  });

  it("保存失败：保留草稿与弹窗，只提示错误", async () => {
    const { editor, refreshModels, applyServerModel } = setupEditor();
    apiMock.updateModelInfo.mockRejectedValue(new Error("服务不可用"));

    editor.openModelDialog(row);
    editor.modelDraft.display_name = "草稿不能丢";
    const saved = await editor.saveModel();

    expect(saved).toBe(false);
    expect(editor.modelDialogVisible.value).toBe(true);
    expect(editor.modelDraft.display_name).toBe("草稿不能丢");
    expect(refreshModels).not.toHaveBeenCalled();
    expect(applyServerModel).not.toHaveBeenCalled();
    expect(messageMock.error).toHaveBeenCalledWith("服务不可用");
  });

  it("旧保存响应不会关闭后来打开的弹窗、不会覆盖新草稿", async () => {
    const { editor, applyServerModel, refreshModels } = setupEditor();
    const pending = deferred<ModelInfoResponsePayload>();
    apiMock.updateModelInfo.mockReturnValue(pending.promise);

    editor.openModelDialog(row);
    const saving = editor.saveModel();
    // 用户关闭弹窗后打开另一个模型
    editor.modelDialogVisible.value = false;
    await nextTick();
    editor.openModelDialog(otherRow);

    pending.resolve(savedPayload({ ...row, display_name: "旧响应" }));
    await saving;

    expect(editor.modelDialogVisible.value).toBe(true);
    expect(editor.modelDraft.id).toBe("model-b");
    expect(editor.modelDraft.model_key).toBe("gpt-test-02");
    expect(editor.modelDraft.display_name).toBe("GPT Test 02");
    // 列表行仍然以服务端结果为准刷新
    expect(applyServerModel).toHaveBeenCalledTimes(1);
    expect(refreshModels).toHaveBeenCalledTimes(1);
  });

  it("Catalog JSON 非法时不发请求并保留弹窗", async () => {
    const { editor, refreshModels } = setupEditor();
    editor.openModelDialog(row);
    editor.catalogText.value = "[]";
    const saved = await editor.saveModel();
    expect(saved).toBe(false);
    expect(apiMock.updateModelInfo).not.toHaveBeenCalled();
    expect(editor.modelDialogVisible.value).toBe(true);
    expect(refreshModels).not.toHaveBeenCalled();
    expect(messageMock.error).toHaveBeenCalledWith("Catalog JSON 必须是 JSON 对象");
  });

  it("新增模型走 create 接口", async () => {
    const { editor, refreshModels } = setupEditor();
    apiMock.createModelInfo.mockResolvedValue(savedPayload({ ...row, id: "model-new" }));
    editor.openModelDialog(null);
    editor.modelDraft.model_key = "brand-new";
    await editor.saveModel();
    expect(apiMock.updateModelInfo).not.toHaveBeenCalled();
    expect(apiMock.createModelInfo).toHaveBeenCalledTimes(1);
    expect(apiMock.createModelInfo.mock.calls[0][0].model_key).toBe("brand-new");
    expect(refreshModels).toHaveBeenCalledTimes(1);
  });
});

describe("useModelCatalogEditor 草稿脏状态", () => {
  it("打开弹窗但未修改时不脏", () => {
    const { editor } = setupEditor();
    editor.openModelDialog(row);
    expect(editor.modelDialogVisible.value).toBe(true);
    expect(editor.modelDraftDirty.value).toBe(false);
  });

  it("修改表单字段后变脏，改回原值后不脏", () => {
    const { editor } = setupEditor();
    editor.openModelDialog(row);

    editor.modelDraft.display_name = "改过的名称";
    expect(editor.modelDraftDirty.value).toBe(true);

    editor.modelDraft.display_name = row.display_name as string;
    expect(editor.modelDraftDirty.value).toBe(false);
  });

  it("修改 Catalog JSON 也算脏（与表单草稿一起快照）", () => {
    const { editor } = setupEditor();
    editor.openModelDialog(row);

    editor.catalogText.value = JSON.stringify({ context_window: 256000 });
    expect(editor.modelDraftDirty.value).toBe(true);
  });

  it("保存成功后关闭弹窗并重置脏状态", async () => {
    const { editor } = setupEditor();
    apiMock.updateModelInfo.mockResolvedValue(savedPayload({ ...row, display_name: "服务端名称" }));

    editor.openModelDialog(row);
    editor.modelDraft.display_name = "本地修改";
    expect(editor.modelDraftDirty.value).toBe(true);

    await expect(editor.saveModel()).resolves.toBe(true);
    await nextTick();

    expect(editor.modelDialogVisible.value).toBe(false);
    expect(editor.modelDraftDirty.value).toBe(false);
  });

  it("保存失败保持弹窗与脏状态", async () => {
    const { editor } = setupEditor();
    apiMock.updateModelInfo.mockRejectedValue(new Error("服务不可用"));

    editor.openModelDialog(row);
    editor.modelDraft.display_name = "草稿不能丢";
    await expect(editor.saveModel()).resolves.toBe(false);

    expect(editor.modelDialogVisible.value).toBe(true);
    expect(editor.modelDraftDirty.value).toBe(true);
  });

  it("取消关闭弹窗后重置脏状态", async () => {
    const { editor } = setupEditor();
    editor.openModelDialog(row);
    editor.modelDraft.display_name = "改了但放弃";
    expect(editor.modelDraftDirty.value).toBe(true);

    editor.modelDialogVisible.value = false;
    await nextTick();

    expect(editor.modelDraftDirty.value).toBe(false);
  });
});

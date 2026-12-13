import { computed, onScopeDispose, reactive, ref, watch, type Ref } from "vue";
import { isAbortError, toErrorMessage } from "@/shared/http/client";
import {
  createModelInfo,
  updateModelInfo,
  type ModelInfo,
  type ModelInfoUpsertPayload,
} from "../api/modelCatalog";
import { buildEditorPayload, createEditorDraft, editorCatalogText } from "../state/modelEditorDraft";
import { MODEL_CATALOG_PROVIDER_ALL } from "../state/modelCatalogQuery";
import type { ModelEditorDraft } from "../types";

export interface UseModelCatalogEditorOptions {
  providers: Ref<Array<{ code: string; name: string }>>;
  providersLoading: Ref<boolean>;
  providersLoadFailed: Ref<boolean>;
  activeProvider: Ref<string>;
  openProviderDialog: (continueToModel?: boolean) => void;
  /** 列表重新查询（保存成功后以服务端数据回填）。 */
  refreshModels: () => Promise<unknown>;
  /** 保存成功时先就地替换列表行，减少旧值闪现。 */
  applyServerModel: (model: ModelInfo) => void;
  /** 提示由页面持有，原打开/提交/刷新和异常时机保持。 */
  onInfo: (message: string) => void;
  onWarning: (message: string) => void;
  onError: (message: string) => void;
  onSuccess: (message: string) => void;
}

/**
 * 全局模型编辑弹窗：草稿、提交与保存竞态处理。
 *
 * 竞态规则：
 * - 保存成功后先用服务端返回的模型回填草稿/列表行，再重新查询列表；
 * - 失败保留草稿并提示，不关闭弹窗；
 * - 每次打开/关闭弹窗都会推进 dialogToken，旧保存响应不得关闭新弹窗、不得覆盖新草稿。
 */
export function useModelCatalogEditor(options: UseModelCatalogEditorOptions) {
  const modelDraft = reactive<ModelEditorDraft>(createEditorDraft());
  const catalogText = ref("{}");
  const modelDialogVisible = ref(false);
  const modelSaving = ref(false);
  /** 打开模型弹窗时的草稿快照签名；null 表示弹窗未打开，不参与脏判定。 */
  const modelDraftSnapshot = ref<string | null>(null);

  let dialogToken = 0;
  let disposed = false;

  onScopeDispose(() => {
    disposed = true;
  });

  /** 模型编辑弹窗草稿签名：表单草稿 + Catalog JSON 都算未保存修改。 */
  function modelDraftSignature(): string {
    return JSON.stringify(modelDraft) + "\u0000" + catalogText.value;
  }

  /** 模型弹窗是否相对打开时快照有修改（打开但未修改不算脏）。 */
  const modelDraftDirty = computed(
    () => modelDraftSnapshot.value !== null && modelDraftSignature() !== modelDraftSnapshot.value,
  );

  // 直接通过 v-model 关闭弹窗（取消按钮）也要让旧保存响应失效并重置脏状态。
  // flush: "sync" 保证关闭后立刻可读，组合式在组件外（测试）使用时也成立。
  watch(
    modelDialogVisible,
    (visible) => {
      if (!visible) {
        dialogToken += 1;
        modelDraftSnapshot.value = null;
      }
    },
    { flush: "sync" },
  );

  function openModelDialog(row: ModelInfo | null = null): void {
    if (!row && options.providersLoading.value) {
      options.onInfo("供应商正在加载，请稍后");
      return;
    }
    if (!row && options.providersLoadFailed.value) {
      options.onError("供应商加载失败，请先刷新");
      return;
    }
    if (!row && options.providers.value.length === 0) {
      options.onWarning("请先新增供应商");
      options.openProviderDialog(true);
      return;
    }

    const providerCode =
      options.activeProvider.value !== MODEL_CATALOG_PROVIDER_ALL
        ? options.activeProvider.value
        : options.providers.value[0]?.code || "";
    dialogToken += 1;
    Object.assign(modelDraft, createEditorDraft(row, providerCode));
    catalogText.value = editorCatalogText(row);
    modelDraftSnapshot.value = modelDraftSignature();
    modelDialogVisible.value = true;
  }

  /** 复制模型：清空 id 并把 model_key 加 -copy 后缀，再按新增模型打开。 */
  function copyModel(row: ModelInfo): void {
    const cloned = JSON.parse(JSON.stringify(row)) as ModelInfo;
    cloned.id = null as unknown as string;
    cloned.model_key = `${row.model_key}-copy`;
    openModelDialog(cloned);
  }

  async function saveModel(): Promise<boolean> {
    if (modelSaving.value) return false;

    let payload: ModelInfoUpsertPayload;
    try {
      payload = buildEditorPayload(modelDraft, catalogText.value);
    } catch (error) {
      options.onError(toErrorMessage(error));
      return false;
    }

    const token = dialogToken;
    const draftId = modelDraft.id;
    modelSaving.value = true;
    try {
      const data = draftId ? await updateModelInfo(draftId, payload) : await createModelInfo(payload);
      if (disposed) return false;
      const saved = data?.model ?? null;

      if (saved) {
        options.applyServerModel(saved);
        if (dialogToken === token) {
          Object.assign(modelDraft, createEditorDraft(saved, saved.provider_code));
          catalogText.value = editorCatalogText(saved);
        }
      }

      if (dialogToken === token) {
        modelDialogVisible.value = false;
        dialogToken += 1;
      }

      await options.refreshModels();
      if (!disposed) options.onSuccess("模型信息已保存");
      return true;
    } catch (error) {
      if (isAbortError(error)) return false;
      // 失败保留草稿与弹窗，仅提示错误。
      options.onError(toErrorMessage(error));
      return false;
    } finally {
      modelSaving.value = false;
    }
  }

  return {
    modelDraft,
    catalogText,
    modelDialogVisible,
    modelSaving,
    modelDraftDirty,
    openModelDialog,
    copyModel,
    saveModel,
  };
}

export type ModelCatalogEditorApi = ReturnType<typeof useModelCatalogEditor>;

import { ref, type ComputedRef } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { ElMessageBox } from "element-plus/es/components/message-box/index.mjs";
import { isAbortError, toErrorMessage } from "@/shared/http/client";
import { batchModelInfos, type ModelBatchAction, type ModelInfo } from "../api/modelCatalog";

export interface UseModelCatalogBatchOptions {
  selectedModels: ComputedRef<ModelInfo[]>;
  selectedIds: () => string[];
  clearSelection: () => void;
  refreshModels: () => Promise<unknown>;
}

/**
 * 批量启用 / 停用 / 删除。
 *
 * 与原页面一致：删除只允许停用状态的模型，其余情况给出中文提示；
 * 请求成功后清空选择并重新查询列表。
 */
export function useModelCatalogBatch(options: UseModelCatalogBatchOptions) {
  const batchAction = ref<"" | ModelBatchAction>("");

  async function runBatch(action: ModelBatchAction, ids: string[] = options.selectedIds()): Promise<void> {
    if (ids.length === 0 || batchAction.value) return;
    batchAction.value = action;
    try {
      const data = await batchModelInfos(action, ids);
      const updated = data?.updated_ids?.length || 0;
      const deleted = data?.deleted_ids?.length || 0;
      const errors = Array.isArray(data?.errors) ? data.errors : [];
      if (action === "delete") {
        ElMessage.success(`已删除 ${deleted} 个模型`);
      } else {
        ElMessage.success(`已${action === "enable" ? "启用" : "停用"} ${updated} 个模型`);
      }
      if (errors.length > 0) {
        ElMessage.warning(errors.join("；"));
      }
      options.clearSelection();
      await options.refreshModels();
    } catch (error) {
      if (isAbortError(error)) return;
      ElMessage.error(toErrorMessage(error));
    } finally {
      batchAction.value = "";
    }
  }

  async function batchEnable(): Promise<void> {
    await runBatch("enable");
  }

  async function batchDisable(): Promise<void> {
    await runBatch("disable");
  }

  async function batchDelete(): Promise<void> {
    const targetIds = options.selectedIds();
    const enabledCount = options.selectedModels.value.filter((model) => model.enabled !== false).length;
    const willDelete = options.selectedModels.value.filter((model) => model.enabled === false);
    if (enabledCount > 0) {
      ElMessage.warning(`批量删除仅支持停用状态模型，其中 ${enabledCount} 个启用模型请先停用`);
      return;
    }
    if (willDelete.length === 0) return;
    try {
      await ElMessageBox.confirm(
        `确定删除 ${willDelete.length} 个模型？删除后不可恢复。`,
        "批量删除",
        { type: "warning", confirmButtonText: "删除", cancelButtonText: "取消" },
      );
    } catch {
      return;
    }
    await runBatch("delete", targetIds);
  }

  return {
    batchAction,
    runBatch,
    batchEnable,
    batchDisable,
    batchDelete,
  };
}

export type ModelCatalogBatchApi = ReturnType<typeof useModelCatalogBatch>;

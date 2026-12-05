import {
  applyModelCatalogDryRun,
  applyModelCatalogImport,
  createModelCatalogImportState,
  failModelCatalogImport,
  resetModelCatalogImport,
} from "./modelCatalogImportState.js";
import type { ModelCatalogImportResult, ModelCatalogSyncMode } from "../api/modelCatalog";
import type { ModelCatalogImportOrigin, ModelCatalogImportState } from "../types";

/**
 * 模型目录导入 / 同步的状态机（纯函数）。
 *
 * 状态字段与 `modelCatalogImportState.js` 完全一致，转换仍委托给那组既有函数，
 * 保证渠道等其它使用方看到的语义不变；这里补上「事件 -> 下一状态」的统一入口，
 * 让组合式逻辑只负责请求编排，状态推进可以单独测试。
 */

export type ModelCatalogImportAction =
  | { type: "reset" }
  | { type: "open-file"; fileName: string; document: Record<string, unknown> }
  | {
      type: "dry-run-result";
      fileName?: string;
      document?: Record<string, unknown> | null;
      result: ModelCatalogImportResult;
    }
  | { type: "fail"; message: string }
  | { type: "open-sync-confirm" }
  | { type: "start-sync"; mode: ModelCatalogSyncMode }
  | { type: "import-result"; result: ModelCatalogImportResult }
  | { type: "set-origin"; origin: ModelCatalogImportOrigin }
  | { type: "set-overwrite-confirmed"; value: boolean };

function cloneImportState(state: ModelCatalogImportState): ModelCatalogImportState {
  return { ...state, errors: [...state.errors] };
}

export function createImportFlowState(): ModelCatalogImportState {
  return createModelCatalogImportState() as unknown as ModelCatalogImportState;
}

/** pure reducer：复制后推进，调用方既可以用 reactive 状态，也可以直接持有一个普通对象。 */
export function reduceModelCatalogImport(
  state: ModelCatalogImportState,
  action: ModelCatalogImportAction,
): ModelCatalogImportState {
  const next = cloneImportState(state);
  switch (action.type) {
    case "reset":
      resetModelCatalogImport(next);
      return next;
    case "set-origin":
      next.origin = action.origin;
      return next;
    case "open-file":
      next.document = action.document;
      next.fileName = action.fileName;
      next.origin = "file";
      return next;
    case "dry-run-result":
      applyModelCatalogDryRun(next, action.fileName ?? "", action.document ?? null, action.result);
      return next;
    case "fail":
      failModelCatalogImport(next, action.message);
      return next;
    case "open-sync-confirm":
      resetModelCatalogImport(next);
      next.origin = "sync";
      next.phase = "confirm";
      return next;
    case "start-sync":
      resetModelCatalogImport(next);
      next.origin = action.mode === "overwrite" ? "overwrite" : "sync";
      next.phase = "loading";
      return next;
    case "import-result":
      applyModelCatalogImport(next, action.result);
      return next;
    case "set-overwrite-confirmed":
      next.overwriteConfirmed = action.value;
      return next;
    default:
      return next;
  }
}

/** 提交阶段要调用的端点：同步（增量/覆盖）或导入本地文件。 */
export type ModelCatalogImportRequest =
  | { kind: "sync"; mode: ModelCatalogSyncMode }
  | { kind: "file"; document: Record<string, unknown> };

export function selectImportRequest(state: ModelCatalogImportState): ModelCatalogImportRequest | null {
  if (state.origin === "sync" || state.origin === "overwrite") {
    return { kind: "sync", mode: state.origin === "overwrite" ? "overwrite" : "incremental" };
  }
  if (state.origin === "file") {
    if (!state.document) return null;
    return { kind: "file", document: state.document };
  }
  return null;
}

/** 增量同步预检没有新模型：直接提示已是最新并关闭对话框，不进入预览。 */
export function shouldCloseAfterSyncDryRun(
  state: ModelCatalogImportState,
  result: ModelCatalogImportResult | null | undefined,
): boolean {
  if (state.origin !== "sync") return false;
  if (!result) return false;
  const created = Number(result.models?.created || 0);
  const createdKeys = Array.isArray(result.created_model_keys) ? result.created_model_keys : [];
  return created === 0 && createdKeys.length === 0;
}

import { describe, expect, it } from "vitest";
import {
  createImportFlowState,
  reduceModelCatalogImport,
  selectImportRequest,
  shouldCloseAfterSyncDryRun,
  type ModelCatalogImportAction,
} from "./modelCatalogImportFlow";
import type { ModelCatalogImportResult } from "../api/modelCatalog";

function dryRunResult(overrides: Partial<ModelCatalogImportResult> = {}): ModelCatalogImportResult {
  return {
    dry_run: true,
    providers: { created: 1, updated: 0, unchanged: 0 },
    models: { created: 2, updated: 0, unchanged: 0 },
    skipped: 0,
    created_model_keys: ["a", "b"],
    skipped_model_keys: [],
    overwritten_model_keys: [],
    pricing_deleted: 0,
    error_count: 0,
    errors: [],
    ...overrides,
  };
}

function applyAll(state: ReturnType<typeof createImportFlowState>, actions: ModelCatalogImportAction[]) {
  return actions.reduce((current, action) => reduceModelCatalogImport(current, action), state);
}

describe("导入状态机 reducer", () => {
  it("重置回到 idle 且不共享引用", () => {
    const initial = createImportFlowState();
    const failed = reduceModelCatalogImport(initial, { type: "fail", message: "boom" });
    expect(failed.phase).toBe("error");
    expect(failed.errors).toEqual(["boom"]);
    expect(initial.phase).toBe("idle");
    expect(initial.errors).toEqual([]);

    const reset = reduceModelCatalogImport(failed, { type: "reset" });
    expect(reset.phase).toBe("idle");
    expect(reset.errors).toEqual([]);
    expect(reset.origin).toBe("file");
  });

  it("打开本地文件后进入预览态", () => {
    const document = { type: "model_catalog", version: 2, providers: [], models: [] };
    const state = applyAll(createImportFlowState(), [
      { type: "open-file", fileName: "catalog.json", document },
      { type: "dry-run-result", fileName: "catalog.json", document, result: dryRunResult() },
    ]);
    expect(state.phase).toBe("preview");
    expect(state.origin).toBe("file");
    expect(state.preview).toBe(true);
    expect(state.fileName).toBe("catalog.json");
    expect(state.document).toBe(document);
    expect(state.dryRun?.models.created).toBe(2);
  });

  it("同步确认 -> 加载 -> 预览 -> 完成", () => {
    const confirming = reduceModelCatalogImport(createImportFlowState(), { type: "open-sync-confirm" });
    expect(confirming.phase).toBe("confirm");
    expect(confirming.origin).toBe("sync");

    const loading = reduceModelCatalogImport(confirming, { type: "start-sync", mode: "overwrite" });
    expect(loading.phase).toBe("loading");
    expect(loading.origin).toBe("overwrite");
    expect(loading.dryRun).toBeNull();

    const preview = reduceModelCatalogImport(loading, {
      type: "dry-run-result",
      result: dryRunResult({ overwritten_model_keys: ["x"] }),
    });
    expect(preview.phase).toBe("preview");
    expect(preview.origin).toBe("overwrite");

    const done = reduceModelCatalogImport(preview, {
      type: "import-result",
      result: dryRunResult({ dry_run: false }),
    });
    expect(done.phase).toBe("done");
    expect(done.confirmed).toBe(true);
    expect(done.preview).toBe(false);
  });

  it("失败会清空 dry run 并记录错误", () => {
    const preview = applyAll(createImportFlowState(), [
      { type: "open-sync-confirm" },
      { type: "start-sync", mode: "incremental" },
      { type: "dry-run-result", result: dryRunResult() },
    ]);
    const failed = reduceModelCatalogImport(preview, { type: "fail", message: "远端不可达" });
    expect(failed.phase).toBe("error");
    expect(failed.dryRun).toBeNull();
    expect(failed.errors).toEqual(["远端不可达"]);
    expect(failed.overwriteConfirmed).toBe(false);
  });

  it("覆盖确认与来源可单独更新", () => {
    const confirmed = reduceModelCatalogImport(
      createImportFlowState(),
      { type: "set-overwrite-confirmed", value: true },
    );
    expect(confirmed.overwriteConfirmed).toBe(true);
    expect(confirmed.phase).toBe("idle");

    const origin = reduceModelCatalogImport(confirmed, { type: "set-origin", origin: "file" });
    expect(origin.origin).toBe("file");
    expect(origin.overwriteConfirmed).toBe(true);
  });
});

describe("提交请求选择", () => {
  it("同步与覆盖模式走 sync 端点", () => {
    const sync = { ...createImportFlowState(), origin: "sync" as const };
    expect(selectImportRequest(sync)).toEqual({ kind: "sync", mode: "incremental" });
    const overwrite = { ...createImportFlowState(), origin: "overwrite" as const };
    expect(selectImportRequest(overwrite)).toEqual({ kind: "sync", mode: "overwrite" });
  });

  it("文件模式需要已解析文档", () => {
    const empty = { ...createImportFlowState(), origin: "file" as const };
    expect(selectImportRequest(empty)).toBeNull();
    const document = { type: "model_catalog", version: 2, providers: [], models: [] };
    const withDoc = { ...empty, document };
    expect(selectImportRequest(withDoc)).toEqual({ kind: "file", document });
  });

  it("增量同步预检无新增时关闭对话框", () => {
    const syncState = { ...createImportFlowState(), origin: "sync" as const };
    expect(shouldCloseAfterSyncDryRun(syncState, dryRunResult({ models: { created: 0, updated: 0, unchanged: 3 }, created_model_keys: [] }))).toBe(true);
    expect(shouldCloseAfterSyncDryRun(syncState, dryRunResult())).toBe(false);
    const overwriteState = { ...createImportFlowState(), origin: "overwrite" as const };
    expect(shouldCloseAfterSyncDryRun(overwriteState, dryRunResult({ models: { created: 0, updated: 0, unchanged: 3 }, created_model_keys: [] }))).toBe(false);
    expect(shouldCloseAfterSyncDryRun(syncState, null)).toBe(false);
  });
});

import { computed, onScopeDispose, reactive, ref, type Ref } from "vue";
import { isAbortError, toErrorMessage } from "@/shared/http/client";
import { createRequestScope } from "@/shared/utils/async";
import { downloadJson } from "@/shared/utils/download";
import {
  exportModelCatalog,
  importModelCatalog,
  syncModelCatalog,
  type ModelCatalogSyncMode,
  type ModelCatalogTransferDocument,
} from "../api/modelCatalog";
import { parseModelCatalogFile } from "../state/modelCatalogImportState.js";
import {
  createImportFlowState,
  reduceModelCatalogImport,
  selectImportRequest,
  shouldCloseAfterSyncDryRun,
  type ModelCatalogImportAction,
} from "../state/modelCatalogImportFlow";
import { canConfirmCatalogImport, catalogImportDialogTitle } from "../state/modelCatalogPresentation";

export interface UseModelCatalogImportOptions {
  /** 导入 / 同步写入成功后刷新供应商 + 模型列表。 */
  onImported: () => Promise<unknown> | void;
  onWarning: (message: string) => void;
  onError: (message: string) => void;
  onInfo: (message: string) => void;
}

/**
 * 模型目录导入 / 导出 / 远端同步。
 *
 * 状态推进交给 `state/modelCatalogImportFlow.ts` 的 reducer；这里只做请求编排：
 * - 预览请求（本地文件 dry run / 远端同步 dry run）可被下一次动作或关闭弹窗取消；
 * - 代次守卫保证旧预览结果不会写进新打开的对话框；
 * - 提交失败保留错误信息，成功后才刷新列表。
 */
export function useModelCatalogImport(options: UseModelCatalogImportOptions) {
  const importState = reactive(createImportFlowState());
  const visible = ref(false);
  const exporting = ref(false);
  const importing = ref(false);
  const syncing = ref(false);
  const syncOverwrite = ref(false);
  const fileInput: Ref<HTMLInputElement | null> = ref(null);

  const previewScope = createRequestScope();
  const commitScope = createRequestScope();
  let previewGeneration = 0;
  let commitGeneration = 0;
  let disposed = false;

  onScopeDispose(() => {
    disposed = true;
    previewScope.abort();
    commitScope.abort();
  });

  const dialogTitle = computed(() => catalogImportDialogTitle(importState.origin));
  const canConfirm = computed(() => canConfirmCatalogImport(importState));

  function dispatch(action: ModelCatalogImportAction): void {
    Object.assign(importState, reduceModelCatalogImport(importState, action));
  }

  const busy = computed(() => importing.value || syncing.value);

  function closeDialog(): void {
    // 关闭时同时让预览与提交两个代次失效：提交请求已在服务端生效时无法回滚，
    // 但迟到的响应绝不能再把下一次打开的弹窗推进到 done。
    previewScope.abort();
    commitScope.abort();
    previewGeneration += 1;
    commitGeneration += 1;
    visible.value = false;
    importing.value = false;
    syncing.value = false;
    dispatch({ type: "reset" });
  }

  /**
   * Element Plus 的 before-close 入口：提交/预检进行中禁止关闭，
   * 避免用户关闭后迟到响应污染新弹窗；其它关闭途径统一走 closeDialog。
   */
  function requestClose(done?: () => void): void {
    if (busy.value) {
      options.onWarning("正在处理中，请稍候");
      return;
    }
    closeDialog();
    done?.();
  }

  function selectCatalogFile(): void {
    fileInput.value?.click();
  }

  async function exportCatalog(): Promise<boolean> {
    if (exporting.value) return false;
    exporting.value = true;
    try {
      const data = await exportModelCatalog();
      if (disposed) return false;
      downloadJson(`model-catalog-${Date.now()}.json`, data);
      return true;
    } catch (error) {
      if (isAbortError(error)) return false;
      options.onError(toErrorMessage(error));
      return false;
    } finally {
      exporting.value = false;
    }
  }

  async function handleCatalogFileSelected(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = "";
    if (!file) return;

    let parsedDocument: Record<string, unknown>;
    try {
      parsedDocument = parseModelCatalogFile(await file.text(), file.name) as Record<string, unknown>;
    } catch (error) {
      options.onError(toErrorMessage(error));
      return;
    }
    if (disposed) return;

    dispatch({ type: "open-file", fileName: file.name, document: parsedDocument });
    visible.value = true;

    const current = ++previewGeneration;
    const signal = previewScope.begin();
    importing.value = true;
    try {
      const data = await importModelCatalog(parsedDocument as unknown as ModelCatalogTransferDocument, true, signal);
      if (current !== previewGeneration || disposed) return;
      dispatch({ type: "dry-run-result", fileName: file.name, document: parsedDocument, result: data });
    } catch (error) {
      if (isAbortError(error) || current !== previewGeneration || disposed) return;
      dispatch({ type: "fail", message: toErrorMessage(error) });
    } finally {
      if (current === previewGeneration) importing.value = false;
    }
  }

  function handleImportCommand(command: string): void {
    if (command === "file") {
      selectCatalogFile();
      return;
    }
    if (command === "sync") {
      syncOverwrite.value = false;
      dispatch({ type: "open-sync-confirm" });
      visible.value = true;
    }
  }

  function beginSync(): void {
    void startSync(syncOverwrite.value ? "overwrite" : "incremental");
  }

  async function startSync(mode: ModelCatalogSyncMode): Promise<void> {
    const current = ++previewGeneration;
    const signal = previewScope.begin();
    dispatch({ type: "start-sync", mode });
    visible.value = true;
    syncing.value = true;
    try {
      const data = await syncModelCatalog(mode, true, signal);
      if (current !== previewGeneration || disposed) return;
      if (shouldCloseAfterSyncDryRun(importState, data)) {
        closeDialog();
        options.onInfo("没有新模型，已是最新");
        return;
      }
      dispatch({ type: "dry-run-result", result: data });
    } catch (error) {
      if (isAbortError(error) || current !== previewGeneration || disposed) return;
      dispatch({ type: "fail", message: toErrorMessage(error) });
    } finally {
      if (current === previewGeneration) syncing.value = false;
    }
  }

  async function confirmImport(): Promise<boolean> {
    if (!canConfirm.value) return false;
    const request = selectImportRequest(importState);
    if (!request) return false;

    const current = ++commitGeneration;
    const signal = commitScope.begin();
    importing.value = true;
    try {
      const data =
        request.kind === "sync"
          ? await syncModelCatalog(request.mode, false, signal)
          : await importModelCatalog(request.document as unknown as ModelCatalogTransferDocument, false, signal);
      if (current !== commitGeneration || disposed) return false;
      dispatch({ type: "import-result", result: data });
      await options.onImported();
      return true;
    } catch (error) {
      if (isAbortError(error) || current !== commitGeneration || disposed) return false;
      dispatch({ type: "fail", message: toErrorMessage(error) });
      return false;
    } finally {
      if (current === commitGeneration) importing.value = false;
    }
  }

  return {
    catalogImportState: importState,
    catalogImportVisible: visible,
    catalogDialogTitle: dialogTitle,
    canConfirmImport: canConfirm,
    catalogExporting: exporting,
    catalogImporting: importing,
    catalogSyncing: syncing,
    syncOverwrite,
    catalogFileInput: fileInput,
    catalogImportBusy: busy,
    requestCloseCatalogImportDialog: requestClose,
    exportCatalog,
    selectCatalogFile,
    handleCatalogFileSelected,
    handleCatalogImportCommand: handleImportCommand,
    beginSync,
    startSync,
    confirmCatalogImport: confirmImport,
    closeCatalogImportDialog: closeDialog,
  };
}

export type ModelCatalogImportApi = ReturnType<typeof useModelCatalogImport>;

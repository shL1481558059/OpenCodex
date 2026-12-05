import { afterEach, describe, expect, it, vi } from "vitest";
import { effectScope, type EffectScope } from "vue";
import { flushPromises } from "@vue/test-utils";

const mocks = vi.hoisted(() => ({
  sync: vi.fn(),
  importCatalog: vi.fn(),
  exportCatalog: vi.fn(),
}));

vi.mock("../api/modelCatalog", () => ({
  syncModelCatalog: (...args: unknown[]) => mocks.sync(...args),
  importModelCatalog: (...args: unknown[]) => mocks.importCatalog(...args),
  exportModelCatalog: (...args: unknown[]) => mocks.exportCatalog(...args),
}));

import { useModelCatalogImport } from "./useModelCatalogImport";

const DRY_RUN_RESULT = {
  dry_run: true,
  providers: { created: 0, unchanged: 1 },
  models: { created: 1, skipped: 0 },
  created_model_keys: ["m1"],
};

const COMMIT_RESULT = {
  dry_run: false,
  providers: { created: 0, unchanged: 1 },
  models: { created: 1, skipped: 0 },
};

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

let scope: EffectScope | null = null;

afterEach(() => {
  scope?.stop();
  scope = null;
  vi.clearAllMocks();
});

function setup(onImported = vi.fn(async () => undefined)) {
  let importApi!: ReturnType<typeof useModelCatalogImport>;
  scope = effectScope();
  scope.run(() => {
    importApi = useModelCatalogImport({ onImported });
  });
  return { importApi, onImported };
}

describe("模型目录导入提交代次隔离", () => {
  it("提交进行中禁止关闭弹窗", async () => {
    const pending = deferred<unknown>();
    mocks.sync.mockResolvedValueOnce(DRY_RUN_RESULT).mockReturnValueOnce(pending.promise);
    const { importApi } = setup();
    await importApi.startSync("incremental");
    expect(importApi.catalogImportState.phase).toBe("preview");
    expect(importApi.canConfirmImport.value).toBe(true);

    void importApi.confirmCatalogImport();
    await flushPromises();
    expect(importApi.catalogImportBusy.value).toBe(true);

    const done = vi.fn();
    importApi.requestCloseCatalogImportDialog(done);
    expect(done).not.toHaveBeenCalled();
    expect(importApi.catalogImportVisible.value).toBe(true);

    pending.resolve(COMMIT_RESULT);
    await flushPromises();
  });

  it("提交中关闭后，迟到响应不能把新弹窗推进到 done", async () => {
    const pending = deferred<unknown>();
    mocks.sync.mockResolvedValueOnce(DRY_RUN_RESULT).mockReturnValueOnce(pending.promise);
    const { importApi, onImported } = setup();
    await importApi.startSync("incremental");

    const confirmation = importApi.confirmCatalogImport();
    await flushPromises();

    // 关闭（程序化关闭绕过 before-close）后重新打开同步确认弹窗。
    importApi.closeCatalogImportDialog();
    expect(importApi.catalogImportVisible.value).toBe(false);
    expect(importApi.catalogImportState.phase).toBe("idle");

    importApi.handleCatalogImportCommand("sync");
    expect(importApi.catalogImportState.phase).toBe("confirm");
    expect(importApi.catalogImportVisible.value).toBe(true);

    pending.resolve(COMMIT_RESULT);
    await expect(confirmation).resolves.toBe(false);

    expect(importApi.catalogImportState.phase).toBe("confirm");
    expect(importApi.catalogImportState.confirmed).toBe(false);
    expect(onImported).not.toHaveBeenCalled();
    expect(importApi.catalogImportBusy.value).toBe(false);
  });

  it("空闲时 before-close 正常关闭并调用 done", async () => {
    mocks.sync.mockResolvedValueOnce(DRY_RUN_RESULT);
    const { importApi } = setup();
    await importApi.startSync("incremental");
    expect(importApi.catalogImportVisible.value).toBe(true);

    const done = vi.fn();
    importApi.requestCloseCatalogImportDialog(done);
    expect(done).toHaveBeenCalledTimes(1);
    expect(importApi.catalogImportVisible.value).toBe(false);
    expect(importApi.catalogImportState.phase).toBe("idle");
  });
});

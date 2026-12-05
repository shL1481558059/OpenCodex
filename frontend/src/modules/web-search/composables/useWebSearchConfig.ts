import { computed, getCurrentScope, onScopeDispose, reactive, ref } from "vue";
import { isAbortError, toErrorMessage } from "@/shared/http/client";
import { createGenerationGuard, createRequestScope } from "@/shared/utils/async";
import { downloadJson } from "@/shared/utils/download";
import {
  getWebSearchConfig,
  importWebSearchConfig,
  saveWebSearchConfig,
  testWebSearchKey,
} from "../api/webSearch";
import {
  applyWebSearchTestKeyResult,
  assignWebSearchKeyDraft,
  buildWebSearchExportPayload,
  buildWebSearchImportPayload,
  buildWebSearchKeyFromDraft,
  buildWebSearchSavePayload,
  cloneWebSearchConfig,
  countEnabledWebSearchKeys,
  defaultWebSearchConfig,
  defaultWebSearchKeyDraft,
  formatWebSearchMode,
  formatWebSearchProvider,
  normalizeWebSearchConfig,
  normalizeWebSearchMode,
  normalizeWebSearchStrict,
  normalizeWebSearchTestResult,
  sumWebSearchUsage,
} from "../state/webSearchState";
import type {
  WebSearchConfigDto,
  WebSearchConfigView,
  WebSearchImportPayload,
  WebSearchKeyDraft,
  WebSearchKeyView,
  WebSearchMode,
  WebSearchSavePayload,
  WebSearchTestKeyResponsePayload,
  WebSearchTestResultView,
} from "../types";

/**
 * 领域 API 客户端接口。
 *
 * 页面使用默认实现（直接 import 领域 API）；测试注入 mock 客户端，
 * 从而在没有网络依赖的情况下覆盖保存失败/回滚场景。
 */
export interface WebSearchApiClient {
  readConfig(signal?: AbortSignal): Promise<WebSearchConfigDto>;
  saveConfig(payload: WebSearchSavePayload, signal?: AbortSignal): Promise<WebSearchConfigDto>;
  importConfig(payload: WebSearchImportPayload, signal?: AbortSignal): Promise<WebSearchConfigDto>;
  testKey(id: string, signal?: AbortSignal): Promise<WebSearchTestKeyResponsePayload>;
}

/** 提示回调（默认静默，页面注入 ElMessage）。 */
export interface WebSearchNotifier {
  success(message: string): void;
  error(message: string): void;
}

export interface UseWebSearchConfigOptions {
  client?: WebSearchApiClient;
  notifier?: WebSearchNotifier;
}

/** 导入文件输入（浏览器 File 或测试替身）。 */
export interface WebSearchImportFile {
  text(): Promise<string>;
}

const defaultWebSearchApiClient: WebSearchApiClient = {
  readConfig: (signal) => getWebSearchConfig(signal),
  saveConfig: (payload, signal) => saveWebSearchConfig(payload, signal),
  importConfig: (payload, signal) => importWebSearchConfig(payload, signal),
  testKey: (id, signal) => testWebSearchKey(id, signal),
};

const silentNotifier: WebSearchNotifier = {
  success: () => undefined,
  error: () => undefined,
};

/**
 * Web Search 配置页组合式逻辑。
 *
 * 两个事实来源：
 * - config：已提交配置，只在读取/保存/导入的服务端响应后整体替换；
 * - modeDraft / strictDraft 与 Key 抽屉的 keyDraft：页面草稿。
 *
 * 保存流程统一为「校验 -> 提交 -> 成功后用服务端响应回填已提交配置 -> 提示」；
 * 失败时已提交配置保持不变，草稿回退（Key 抽屉草稿保留），并提示错误。
 */
export function useWebSearchConfig(options: UseWebSearchConfigOptions = {}) {
  const client = options.client ?? defaultWebSearchApiClient;
  const notifier = options.notifier ?? silentNotifier;

  const config = reactive<WebSearchConfigView>(defaultWebSearchConfig());
  const loading = ref(false);
  const saving = ref(false);
  const exporting = ref(false);
  const testingId = ref<string | null>(null);
  const testResult = ref<WebSearchTestResultView | null>(null);
  const modeDraft = ref<WebSearchMode>(config.mode);
  const strictDraft = ref<boolean>(config.strict);
  const keyDrawerVisible = ref(false);
  const keyEditingIndex = ref(-1);
  const keyEditingClientId = ref<string | null>(null);
  const keyDraft = reactive<WebSearchKeyDraft>(
    defaultWebSearchKeyDraft(config.providers, config.default_key_usage_limit),
  );
  /** 打开 Key 抽屉时的草稿快照签名；为 null 表示抽屉未打开，不参与脏判定。 */
  const keyDraftSnapshot = ref<string | null>(null);

  const loadScope = createRequestScope();
  const saveScope = createRequestScope();
  const testScope = createRequestScope();
  const loadGuard = createGenerationGuard();
  const saveGuard = createGenerationGuard();
  const testGuard = createGenerationGuard();

  const providerOptions = computed(() =>
    config.providers.map((provider) => ({
      value: provider,
      label: formatWebSearchProvider(provider),
    })),
  );
  const enabledKeyCount = computed(() =>
    countEnabledWebSearchKeys(config.keys, config.default_key_usage_limit),
  );
  const totalUsage = computed(() => sumWebSearchUsage(config.keys));

  /** Key 草稿签名：只比较用户可编辑的字段（client_id 由打开时写入，参与比较也无妨）。 */
  function keyDraftSignature(value: WebSearchKeyDraft): string {
    return JSON.stringify([
      value.id,
      value.provider,
      value.key,
      value.enabled,
      value.usage_count,
      value.usage_limit,
      value.key_usage_limit,
    ]);
  }

  /** Key 抽屉是否相对打开时快照有修改（新增与编辑共用；打开但未修改不算脏）。 */
  const keyDraftDirty = computed(
    () => keyDraftSnapshot.value !== null && keyDraftSignature(keyDraft) !== keyDraftSnapshot.value,
  );

  function syncDraftsFromCommitted(): void {
    modeDraft.value = config.mode;
    strictDraft.value = config.strict;
  }

  /** 用服务端响应整体替换已提交配置；响应不可用时返回 false，由调用方决定是否重新拉取。 */
  function applyServerConfig(data: WebSearchConfigDto | null | undefined): boolean {
    if (!data || typeof data !== "object" || !Array.isArray(data.keys)) return false;
    Object.assign(config, normalizeWebSearchConfig(data));
    syncDraftsFromCommitted();
    return true;
  }

  async function reloadCommitted(signal?: AbortSignal): Promise<boolean> {
    try {
      const data = await client.readConfig(signal);
      return applyServerConfig(data);
    } catch {
      // 保存/导入已成功，仅回填失败：保持当前已提交配置，不误报保存失败。
      return false;
    }
  }

  /** 读取配置（刷新/首次加载）。可被下一次读取取消并做代次守卫。 */
  async function load(): Promise<boolean> {
    const generation = loadGuard.next();
    const signal = loadScope.begin();
    loading.value = true;
    try {
      const data = await client.readConfig(signal);
      if (!loadGuard.isCurrent(generation)) return false;
      if (!applyServerConfig(data)) {
        notifier.error("Web Search 配置读取失败：响应格式不正确");
        return false;
      }
      return true;
    } catch (error) {
      if (isAbortError(error) || !loadGuard.isCurrent(generation)) return false;
      notifier.error(toErrorMessage(error));
      return false;
    } finally {
      if (loadGuard.isCurrent(generation)) loading.value = false;
    }
  }

  /**
   * 事务式保存：提交候选配置，成功后才用服务端响应替换已提交配置。
   * 失败时已提交配置不变、草稿回退，并提示错误。
   */
  async function saveCandidate(
    candidate: WebSearchConfigView,
    successMessage: string,
  ): Promise<boolean> {
    if (saving.value) return false;
    const generation = saveGuard.next();
    const signal = saveScope.begin();
    saving.value = true;
    try {
      const payload = buildWebSearchSavePayload(candidate);
      const saved = await client.saveConfig(payload, signal);
      if (!saveGuard.isCurrent(generation)) return false;
      if (!applyServerConfig(saved)) await reloadCommitted(signal);
      notifier.success(successMessage);
      return true;
    } catch (error) {
      if (isAbortError(error) || !saveGuard.isCurrent(generation)) return false;
      syncDraftsFromCommitted();
      notifier.error(toErrorMessage(error));
      return false;
    } finally {
      if (saveGuard.isCurrent(generation)) saving.value = false;
    }
  }

  /** 模式切换：先改草稿再提交，失败回退到已提交模式。 */
  async function handleModeChange(value: unknown): Promise<boolean> {
    const next = normalizeWebSearchMode(value);
    if (next === config.mode) {
      modeDraft.value = config.mode;
      return true;
    }
    modeDraft.value = next;
    const saved = await saveCandidate(
      { ...cloneWebSearchConfig(config), mode: next },
      "Web Search 已切换为" + formatWebSearchMode(next) + "模式",
    );
    if (!saved) modeDraft.value = config.mode;
    return saved;
  }

  /** 严格模式切换：先改草稿再提交，失败回退到已提交值。 */
  async function handleStrictChange(value: unknown): Promise<boolean> {
    const next = normalizeWebSearchStrict(value);
    if (next === config.strict) {
      strictDraft.value = config.strict;
      return true;
    }
    strictDraft.value = next;
    const saved = await saveCandidate(
      { ...cloneWebSearchConfig(config), strict: next },
      "Web Search 严格模式已" + (next ? "开启" : "关闭"),
    );
    if (!saved) strictDraft.value = config.strict;
    return saved;
  }

  /** 打开 Key 抽屉：新增（index = -1）或编辑已提交行。 */
  function openKeyDrawer(key: WebSearchKeyView | null = null, index = -1): void {
    keyEditingIndex.value = index;
    keyEditingClientId.value = key?.client_id ?? null;
    Object.assign(
      keyDraft,
      assignWebSearchKeyDraft(key, config.providers, config.default_key_usage_limit),
    );
    keyDraftSnapshot.value = keyDraftSignature(keyDraft);
    keyDrawerVisible.value = true;
  }

  function closeKeyDrawer(): void {
    keyDrawerVisible.value = false;
    keyEditingIndex.value = -1;
    keyEditingClientId.value = null;
    // 正常关闭/保存成功后清理快照；已放弃的输入不再触发路由离开保护。
    keyDraftSnapshot.value = null;
  }

  /**
   * 应用 Key 草稿：校验通过后提交整份配置。
   * 只有保存成功才关闭抽屉并落到已提交配置；失败保留草稿并提示。
   */
  async function applyKeyDraft(): Promise<boolean> {
    let built: WebSearchKeyView;
    try {
      built = buildWebSearchKeyFromDraft(keyDraft, config.providers);
    } catch (error) {
      notifier.error(toErrorMessage(error));
      return false;
    }
    const keys = config.keys.map((item) => ({ ...item }));
    // 编辑目标只按 client_id 定位：抽屉打开期间列表可能被刷新/删减，
    // 找不到原目标时必须停止提交（后端按整份配置替换，回退索引会覆盖别的 Key）。
    const editingClientId = keyEditingClientId.value;
    if (editingClientId) {
      const found = keys.findIndex((item) => item.client_id === editingClientId);
      if (found === -1) {
        notifier.error("要编辑的 Key 已不存在（可能已被其他操作删除），请刷新后重试");
        return false;
      }
      keys.splice(found, 1, built);
    } else {
      keys.push(built);
    }
    const saved = await saveCandidate(
      { ...cloneWebSearchConfig(config), keys },
      "Web Search 配置已生效",
    );
    if (saved) closeKeyDrawer();
    return saved;
  }

  /** 删除 Key：先提交，成功后已提交配置由服务端响应回填，失败不留幽灵行。 */
  async function deleteKey(index: number): Promise<boolean> {
    if (index < 0 || index >= config.keys.length) return false;
    const keys = config.keys
      .filter((_item, itemIndex) => itemIndex !== index)
      .map((item) => ({ ...item }));
    return saveCandidate({ ...cloneWebSearchConfig(config), keys }, "Web Search 配置已生效");
  }

  /** 测试已保存的 Key；切换测试对象时取消上一次请求并做代次守卫。 */
  async function testKey(row: WebSearchKeyView): Promise<WebSearchTestResultView | null> {
    const generation = testGuard.next();
    const signal = testScope.begin();
    testingId.value = row.id;
    testResult.value = null;
    try {
      const result = await client.testKey(row.id ?? "", signal);
      if (!testGuard.isCurrent(generation)) return null;
      const view = normalizeWebSearchTestResult(
        result,
        config.providers,
        config.default_key_usage_limit,
      );
      testResult.value = view;
      if (result?.key) {
        config.keys = applyWebSearchTestKeyResult(
          config.keys,
          result.key,
          config.providers,
          config.default_key_usage_limit,
        );
      }
      return view;
    } catch (error) {
      if (isAbortError(error) || !testGuard.isCurrent(generation)) return null;
      testResult.value = { ok: false, error: toErrorMessage(error) };
      return testResult.value;
    } finally {
      if (testGuard.isCurrent(generation)) testingId.value = null;
    }
  }

  /** 导出已提交配置（含明文，保持既有提示文案）。 */
  function exportConfig(): void {
    exporting.value = true;
    try {
      const payload = buildWebSearchExportPayload(config, new Date().toISOString());
      downloadJson("web-search-" + Date.now() + ".json", payload);
      notifier.success("Web Search 配置已导出（含明文，请妥善保管）");
    } catch (error) {
      notifier.error(toErrorMessage(error));
    } finally {
      exporting.value = false;
    }
  }

  /** 导入文件：解析校验 -> 提交 -> 成功后回填；失败不改动已提交配置。 */
  async function importFile(file: WebSearchImportFile): Promise<boolean> {
    if (saving.value) return false;
    const generation = saveGuard.next();
    const signal = saveScope.begin();
    saving.value = true;
    try {
      const text = await file.text();
      const payload = buildWebSearchImportPayload(text, config.default_key_usage_limit);
      const imported = await client.importConfig(payload, signal);
      if (!saveGuard.isCurrent(generation)) return false;
      if (!applyServerConfig(imported)) await reloadCommitted(signal);
      notifier.success("Web Search 配置导入成功");
      return true;
    } catch (error) {
      if (isAbortError(error) || !saveGuard.isCurrent(generation)) return false;
      notifier.error(toErrorMessage(error) || "导入失败");
      return false;
    } finally {
      if (saveGuard.isCurrent(generation)) saving.value = false;
    }
  }

  /** 离开路由/卸载时取消所有在途请求（本页没有 SSE）。 */
  function dispose(): void {
    loadScope.abort();
    saveScope.abort();
    testScope.abort();
  }

  if (getCurrentScope()) onScopeDispose(dispose);

  return {
    config,
    loading,
    saving,
    exporting,
    testingId,
    testResult,
    modeDraft,
    strictDraft,
    providerOptions,
    enabledKeyCount,
    totalUsage,
    keyDrawerVisible,
    keyEditingIndex,
    keyDraft,
    keyDraftDirty,
    load,
    exportConfig,
    importFile,
    openKeyDrawer,
    closeKeyDrawer,
    applyKeyDraft,
    deleteKey,
    testKey,
    handleModeChange,
    handleStrictChange,
    dispose,
  };
}

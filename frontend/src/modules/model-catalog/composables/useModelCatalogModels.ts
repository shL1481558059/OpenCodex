import { computed, onScopeDispose, reactive, ref, watch, type Ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { isAbortError, toErrorMessage } from "@/shared/http/client";
import { createRequestScope } from "@/shared/utils/async";
import { deleteModelInfo, listModelInfos, type ModelInfo } from "../api/modelCatalog";
import {
  MODEL_CATALOG_PROVIDER_ALL,
  buildModelCatalogRouteQuery,
  buildModelInfoListParams,
  clampModelCatalogPage,
  paginateModels,
  parseModelCatalogQuery,
  pickModelCatalogQuery,
  sameModelCatalogQuery,
  sameModelCatalogQueryState,
  toModelCatalogQuery,
  type ModelCatalogFilters,
  type ModelCatalogQueryState,
} from "../state/modelCatalogQuery";

export interface UseModelCatalogModelsOptions {
  onSuccess: (message: string) => void;
  onError: (message: string) => void;
}

/**
 * 模型列表：服务端筛选 + 客户端分页 + URL 视图状态。
 *
 * - 服务端数据（models）来自 /model-infos，筛选变化时重新查询；
 * - 页码 / 每页数量 / 供应商 / 搜索 / 启用状态写回 route.query（可分享、可恢复）；
 * - 列表请求可被下一次筛选/刷新替代：AbortController 取消 + 代次守卫丢弃旧响应。
 * - 保存成功后的回填只替换单行服务端数据，再由调用方重新查询确认。
 */
export function useModelCatalogModels(options: UseModelCatalogModelsOptions) {
  const route = useRoute();
  const router = useRouter();

  const state = reactive<ModelCatalogQueryState>(parseModelCatalogQuery(route.query));
  const filters = reactive<ModelCatalogFilters>({
    query: state.query,
    enabled: state.enabled,
  });

  const models: Ref<ModelInfo[]> = ref([]);
  const modelsLoading = ref(false);
  const selection = ref<string[]>([]);

  const requestScope = createRequestScope();
  let generation = 0;
  let disposed = false;

  onScopeDispose(() => {
    disposed = true;
    requestScope.abort();
  });

  const pagedModels = computed(() => paginateModels(models.value, state.page, state.pageSize));
  const totalModels = computed(() => models.value.length);
  const selectedModels = computed(() => {
    const selectedIds = new Set(selection.value);
    return models.value.filter((model) => selectedIds.has(model.id));
  });
  const selectedAll = computed(
    () => models.value.length > 0 && selectedModels.value.length === models.value.length,
  );

  /** 把当前视图状态写回 URL；与 URL 已一致时不产生多余的历史记录。 */
  async function syncQuery(): Promise<void> {
    if (sameModelCatalogQuery(pickModelCatalogQuery(route.query), toModelCatalogQuery(state))) return;
    try {
      await router.replace({ query: buildModelCatalogRouteQuery(route.query, state) });
    } catch {
      // 路由替换失败（导航被取消等）不应影响列表本身。
    }
  }

  async function load(): Promise<boolean> {
    const current = ++generation;
    const signal = requestScope.begin();
    modelsLoading.value = true;
    try {
      const data = await listModelInfos(buildModelInfoListParams(state), signal);
      if (current !== generation || disposed) return false;
      models.value = Array.isArray(data?.models) ? data.models : [];
      clearSelection();
      const clamped = clampModelCatalogPage(state.page, models.value.length, state.pageSize);
      if (clamped !== state.page) {
        state.page = clamped;
        void syncQuery();
      }
      return true;
    } catch (error) {
      if (isAbortError(error) || current !== generation || disposed) return false;
      options.onError(toErrorMessage(error));
      return false;
    } finally {
      if (current === generation) modelsLoading.value = false;
    }
  }

  /** 搜索 / 状态筛选：把草稿提交为视图状态，回到第 1 页再查询。 */
  async function loadModels(): Promise<boolean> {
    state.query = String(filters.query ?? "").trim();
    state.enabled = filters.enabled === true ? true : filters.enabled === false ? false : null;
    state.page = 1;
    await syncQuery();
    return load();
  }

  async function setProvider(value: string): Promise<boolean> {
    const provider = String(value || "").trim() || MODEL_CATALOG_PROVIDER_ALL;
    if (provider === state.provider) return load();
    state.provider = provider;
    state.page = 1;
    await syncQuery();
    return load();
  }

  /** 供应商被删除 / 列表变化后，筛选值失效则回到「全部」。 */
  function reconcileProvider(providerCodes: readonly string[]): boolean {
    if (state.provider === MODEL_CATALOG_PROVIDER_ALL) return false;
    if (providerCodes.includes(state.provider)) return false;
    state.provider = MODEL_CATALOG_PROVIDER_ALL;
    state.page = 1;
    void syncQuery();
    return true;
  }

  const activeProvider = computed<string>({
    get: () => state.provider,
    set: (value) => {
      void setProvider(value);
    },
  });

  const page = computed<number>({
    get: () => state.page,
    set: (value) => {
      const next = Math.max(1, Math.trunc(Number(value)) || 1);
      if (next === state.page) return;
      state.page = clampModelCatalogPage(next, models.value.length, state.pageSize);
      void syncQuery();
    },
  });

  const pageSize = computed<number>({
    get: () => state.pageSize,
    set: (value) => {
      const next = Number(value);
      if (!Number.isFinite(next) || next <= 0) return;
      if (next === state.pageSize) return;
      state.pageSize = Math.trunc(next);
      state.page = clampModelCatalogPage(state.page, models.value.length, state.pageSize);
      void syncQuery();
    },
  });

  // 浏览器前进/后退等外部导航：恢复视图状态并重新查询。
  watch(
    () => route.query,
    (query) => {
      const parsed = parseModelCatalogQuery(query);
      if (sameModelCatalogQueryState(parsed, { ...state })) return;
      Object.assign(state, parsed);
      filters.query = parsed.query;
      filters.enabled = parsed.enabled;
      void load();
    },
  );

  function clearSelection(): void {
    selection.value = [];
  }

  function toggleModelSelection(model: ModelInfo, checked: boolean): void {
    const index = selection.value.indexOf(model.id);
    if (checked && index === -1) selection.value.push(model.id);
    else if (!checked && index !== -1) selection.value.splice(index, 1);
  }

  function toggleSelectAll(): void {
    if (selectedAll.value) clearSelection();
    else selection.value = models.value.map((model) => model.id);
  }

  /** 用服务端返回的模型立即替换列表中的同一行（避免等重新查询造成旧值闪现）。 */
  function applyServerModel(model: ModelInfo): void {
    if (!model?.id) return;
    const index = models.value.findIndex((entry) => entry.id === model.id);
    if (index === -1) return;
    models.value.splice(index, 1, model);
  }

  async function removeModel(model: ModelInfo): Promise<boolean> {
    try {
      await deleteModelInfo(model.id);
      if (disposed) return false;
      await load();
      if (disposed) return false;
      options.onSuccess(model.enabled === false ? "模型已删除" : "模型已停用");
      return true;
    } catch (error) {
      if (isAbortError(error)) return false;
      options.onError(toErrorMessage(error));
      return false;
    }
  }

  return {
    state,
    filters,
    models,
    modelsLoading,
    totalModels,
    pagedModels,
    selection,
    selectedModels,
    selectedAll,
    activeProvider,
    page,
    pageSize,
    load,
    loadModels,
    setProvider,
    reconcileProvider,
    applyServerModel,
    removeModel,
    clearSelection,
    toggleModelSelection,
    toggleSelectAll,
  };
}

export type ModelCatalogModelsApi = ReturnType<typeof useModelCatalogModels>;

/**
 * 日志筛选下拉/自动补全数据源。
 *
 * - 普通字段走 /log-filter-options，业务字段（模型/渠道/Key/用户）走各自 select-list；
 * - 同一字段的新请求会取消旧请求并递增代次，旧响应不会覆盖新选项；
 * - 普通字段额外用「草稿筛选签名」守卫：筛选已变化时返回的旧上下文选项直接丢弃；
 * - 自动补全额外用 requestKey 代次，防止切换快捷标识字段后旧建议回填。
 */

import { reactive, type UnwrapNestedRefs } from "vue";
import {
  getLogFilterOptions,
  listApiKeyFilterOptions,
  listChannelFilterOptions,
  listModelFilterOptions,
  listOwnerFilterOptions,
  type SelectOptionRecord
} from "../api/logs";
import { logFilterSignature, normalizeLogFilterValue, type LogFilterState } from "../state/logFilters";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import { toErrorMessage } from "@/shared/http/client";

export interface LogFilterOptionState {
  request_ids: string[];
  conversation_keys: string[];
  conversation_turn_ids: string[];
  conversation_window_ids: string[];
  previous_response_ids: string[];
  models: string[];
  channel_ids: (SelectOptionRecord | string)[];
  owner_usernames: string[];
  api_key_ids: (SelectOptionRecord | string)[];
  paths: string[];
  status_codes: number[];
  request_statuses: string[];
  request_types: string[];
}

export interface LogFilterOptionOptions {
  /** 当前草稿筛选（构建 /log-filter-options 上下文）。 */
  getDraftFilters: () => LogFilterState;
  /** 当前快捷标识字段（建议回填守卫）。 */
  getIdentifierField: () => string;
  /** 错误提示（视图注入 ElMessage.error）。 */
  onError?: (message: string) => void;
}

export type SuggestionCallback = (items: { value: string }[]) => void;

const FIELD_OPTION_KEYS: Record<string, keyof LogFilterOptionState> = {
  request_id: "request_ids",
  conversation_key: "conversation_keys",
  conversation_turn_id: "conversation_turn_ids",
  conversation_window_id: "conversation_window_ids",
  previous_response_id: "previous_response_ids",
  model: "models",
  channel_id: "channel_ids",
  owner_username: "owner_usernames",
  api_key_id: "api_key_ids",
  path: "paths",
  status_code: "status_codes"
};

interface BusinessFieldRoute {
  url: string;
  kind: "text" | "option";
}

const BUSINESS_FIELD_ROUTES: Record<string, BusinessFieldRoute> = {
  model: { url: "/model-infos/select-list", kind: "text" },
  channel_id: { url: "/channels/select-list", kind: "option" },
  api_key_id: { url: "/api-keys/select-list", kind: "option" },
  owner_username: { url: "/users/options", kind: "text" }
};

const FILTER_OPTION_FIELDS = Object.keys(FIELD_OPTION_KEYS);

export function createDefaultFilterOptions(): UnwrapNestedRefs<LogFilterOptionState> {
  return reactive<LogFilterOptionState>({
    request_ids: [],
    conversation_keys: [],
    conversation_turn_ids: [],
    conversation_window_ids: [],
    previous_response_ids: [],
    models: [],
    channel_ids: [],
    owner_usernames: [],
    api_key_ids: [],
    paths: [],
    status_codes: [],
    request_statuses: ["queued", "processing", "success", "failed"],
    request_types: ["main", "ocr", "attempt", "diagnostic"]
  });
}

export function useLogFilterOptions(options: LogFilterOptionOptions) {
  const filterOptions = createDefaultFilterOptions();
  const loading = reactive<Record<string, boolean>>(
    Object.fromEntries(FILTER_OPTION_FIELDS.map((field) => [field, false]))
  );

  // 每字段一条请求作用域 + 代次，用于取消/丢弃过期选项请求。
  const scopes = new Map<string, ReturnType<typeof createRequestScope>>();
  const guards = new Map<string, ReturnType<typeof createGenerationGuard>>();
  const suggestionTokens = new Map<string, number>();

  function scopeFor(field: string) {
    let scope = scopes.get(field);
    if (!scope) {
      scope = createRequestScope();
      scopes.set(field, scope);
    }
    return scope;
  }

  function guardFor(field: string) {
    let guard = guards.get(field);
    if (!guard) {
      guard = createGenerationGuard();
      guards.set(field, guard);
    }
    return guard;
  }

  function report(caught: unknown): void {
    if (isAbortError(caught)) return;
    options.onError?.(toErrorMessage(caught));
  }

  function setOption(key: keyof LogFilterOptionState, values: unknown): void {
    if (Array.isArray(values)) {
      (filterOptions as unknown as Record<string, unknown[]>)[key] = values;
    }
  }

  async function loadBusinessFilterOptions(field: string, query = ""): Promise<unknown[]> {
    const optionKey = FIELD_OPTION_KEYS[field];
    const route = BUSINESS_FIELD_ROUTES[field];
    if (!optionKey || !route) return [];
    const guard = guardFor(field);
    const generation = guard.next();
    const signal = scopeFor(field).begin();
    const queryText = String(query || "").trim();
    const ownerUsername = String(options.getDraftFilters().owner_username || "").trim();
    loading[field] = true;
    try {
      let values: SelectOptionRecord[];
      if (field === "channel_id") values = await listChannelFilterOptions(queryText, ownerUsername, signal);
      else if (field === "api_key_id") values = await listApiKeyFilterOptions(queryText, ownerUsername, signal);
      else if (field === "owner_username") values = await listOwnerFilterOptions(signal);
      else values = await listModelFilterOptions(queryText, signal);
      if (!guard.isCurrent(generation)) return filterOptions[optionKey];

      const normalized = Array.isArray(values) ? values : [];
      if (route.kind === "text") {
        let options2 = normalized.map((item) => ({ id: String(item.id ?? ""), name: String(item.name || "") }));
        if (queryText) {
          const needle = queryText.toLowerCase();
          options2 = options2.filter(
            (item) => item.id.toLowerCase().includes(needle) || item.name.toLowerCase().includes(needle)
          );
        }
        setOption(optionKey, options2.map((item) => item.id));
      } else {
        setOption(optionKey, normalized);
      }
      return filterOptions[optionKey] as unknown[];
    } catch (caught) {
      if (guard.isCurrent(generation)) report(caught);
      return filterOptions[optionKey] as unknown[];
    } finally {
      if (guard.isCurrent(generation)) loading[field] = false;
    }
  }

  async function loadFilterOptions(field: string, query = ""): Promise<unknown[]> {
    const optionKey = FIELD_OPTION_KEYS[field];
    if (!optionKey) return [];
    if (BUSINESS_FIELD_ROUTES[field]) return loadBusinessFilterOptions(field, query);

    const guard = guardFor(field);
    const generation = guard.next();
    const signal = scopeFor(field).begin();
    const draft = options.getDraftFilters();
    const contextSignature = logFilterSignature(draft);
    const queryText = String(query || "").trim();
    loading[field] = true;
    try {
      const params: Record<string, string> = {};
      if (queryText) params.q = queryText;
      for (const [key, value] of Object.entries(draft)) {
        const normalized = normalizeLogFilterValue(key, value);
        if (normalized !== null) params[key] = normalized;
      }
      const data = await getLogFilterOptions(field, params, signal);
      const unchangedContext = contextSignature === logFilterSignature(options.getDraftFilters());
      if (!guard.isCurrent(generation) || !unchangedContext) return filterOptions[optionKey];
      setOption(optionKey, (data as Record<string, unknown>)[optionKey]);
      return filterOptions[optionKey] as unknown[];
    } catch (caught) {
      if (guard.isCurrent(generation)) report(caught);
      return filterOptions[optionKey] as unknown[];
    } finally {
      if (guard.isCurrent(generation)) loading[field] = false;
    }
  }

  async function loadTextFilterSuggestions(
    field: string,
    query: string,
    callback: SuggestionCallback,
    requestKey = field
  ): Promise<void> {
    const token = (suggestionTokens.get(requestKey) || 0) + 1;
    suggestionTokens.set(requestKey, token);
    const queryText = String(query || "").trim();
    if (queryText.length < 2) {
      callback([]);
      return;
    }
    const values = await loadFilterOptions(field, queryText);
    if (suggestionTokens.get(requestKey) !== token) return;
    if (requestKey === "quick_identifier" && options.getIdentifierField() !== field) return;
    callback((values || []).map((value) => ({ value: String(value) })));
  }

  function handleFilterVisible(field: string, visible: boolean): void {
    if (visible) void loadFilterOptions(field);
  }

  function dispose(): void {
    for (const scope of scopes.values()) scope.abort();
    for (const guard of guards.values()) guard.next();
    scopes.clear();
    guards.clear();
    suggestionTokens.clear();
  }

  return {
    filterOptions,
    filterOptionsLoading: loading,
    loadFilterOptions,
    loadTextFilterSuggestions,
    handleFilterVisible,
    dispose
  };
}

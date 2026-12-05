import type {
  WebSearchConfigDto,
  WebSearchConfigView,
  WebSearchExportPayload,
  WebSearchImportPayload,
  WebSearchKeyDraft,
  WebSearchKeyDto,
  WebSearchKeyView,
  WebSearchMode,
  WebSearchSavePayload,
  WebSearchTestKeyResponsePayload,
  WebSearchTestResultView,
} from "../types";

/** 服务商展示文案（与既有 UI 保持一致）。 */
export const WEB_SEARCH_PROVIDER_LABELS: Record<string, string> = {
  tavily: "Tavily",
  keenable: "Keenable",
};

/** 后端支持的处理模式。 */
export const WEB_SEARCH_MODES: readonly WebSearchMode[] = ["simulate", "convert", "disabled"];

/** 处理模式展示文案。 */
export const WEB_SEARCH_MODE_LABELS: Record<WebSearchMode, string> = {
  simulate: "模拟",
  convert: "转换",
  disabled: "关闭",
};

export const DEFAULT_WEB_SEARCH_PROVIDER = "tavily";
export const DEFAULT_WEB_SEARCH_MODE: WebSearchMode = "convert";
export const DEFAULT_WEB_SEARCH_KEY_USAGE_LIMIT = 1000;

/** Key 视角下的用量字段（兼容新旧的 usage_limit / key_usage_limit 命名）。 */
interface WebSearchKeyLimitSource {
  usage_limit?: unknown;
  key_usage_limit?: unknown;
}

function asRecord(value: unknown): Record<string, unknown> | null {
  return value !== null && typeof value === "object" ? (value as Record<string, unknown>) : null;
}

/** 生成新增 Key 的本地行标识（仅用于表格 row-key，保存成功后以服务端 id 为准）。 */
export function createWebSearchClientId(now: number = Date.now()): string {
  return "new-" + now + "-" + Math.random().toString(16).slice(2);
}

/** 服务商列表规范化：去空、小写、去重，至少返回 tavily。 */
export function normalizeWebSearchProviders(providers: unknown): string[] {
  if (!Array.isArray(providers) || providers.length === 0) return [DEFAULT_WEB_SEARCH_PROVIDER];
  const normalized = providers
    .map((provider) => String(provider || "").trim().toLowerCase())
    .filter(Boolean);
  return normalized.length ? Array.from(new Set(normalized)) : [DEFAULT_WEB_SEARCH_PROVIDER];
}

/** 服务商规范化：未知值回落到第一个可用服务商。 */
export function normalizeWebSearchProvider(provider: unknown, providers: unknown): string {
  const options = normalizeWebSearchProviders(providers);
  const normalized = String(provider || options[0]).trim().toLowerCase();
  return options.includes(normalized) ? normalized : options[0];
}

/** 服务商展示名：已知服务商用品牌名，未知值原样展示。 */
export function formatWebSearchProvider(provider: unknown): string {
  const normalized = String(provider || DEFAULT_WEB_SEARCH_PROVIDER).trim().toLowerCase();
  const label = WEB_SEARCH_PROVIDER_LABELS[normalized];
  if (label) return label;
  const raw = typeof provider === "string" ? provider : "";
  return raw || DEFAULT_WEB_SEARCH_PROVIDER;
}

/** 严格模式规范化（缺省视为 true）。 */
export function normalizeWebSearchStrict(value: unknown): boolean {
  return value !== false;
}

/** 处理模式规范化：未知值回落到 convert。 */
export function normalizeWebSearchMode(mode: unknown): WebSearchMode {
  const normalized = String(mode || DEFAULT_WEB_SEARCH_MODE).trim().toLowerCase();
  return (WEB_SEARCH_MODES as readonly string[]).includes(normalized)
    ? (normalized as WebSearchMode)
    : DEFAULT_WEB_SEARCH_MODE;
}

/** 处理模式展示文案。 */
export function formatWebSearchMode(mode: unknown): string {
  return WEB_SEARCH_MODE_LABELS[normalizeWebSearchMode(mode)] || WEB_SEARCH_MODE_LABELS.convert;
}

/** 正整数规范化（非法值回落）。 */
export function normalizePositiveInteger(value: unknown, fallback: number): number {
  const parsed = Number(value);
  return !Number.isFinite(parsed) || parsed <= 0 ? fallback : Math.floor(parsed);
}

/** 非负整数规范化（非法值回落）。 */
export function normalizeNonNegativeInteger(value: unknown, fallback: number): number {
  const parsed = Number(value);
  return !Number.isFinite(parsed) || parsed < 0 ? fallback : Math.floor(parsed);
}

/** 配置的默认单 Key 上限。 */
export function defaultWebSearchKeyUsageLimit(config: { default_key_usage_limit?: unknown }): number {
  return normalizePositiveInteger(config.default_key_usage_limit, DEFAULT_WEB_SEARCH_KEY_USAGE_LIMIT);
}

/** 单个 Key 的实际上限：优先 usage_limit，其次兼容字段 key_usage_limit，最后回落到默认上限。 */
export function webSearchKeyUsageLimit(
  key: WebSearchKeyLimitSource | null | undefined,
  fallbackUsageLimit: number,
): number {
  const fallback = normalizePositiveInteger(fallbackUsageLimit, DEFAULT_WEB_SEARCH_KEY_USAGE_LIMIT);
  return normalizePositiveInteger(key?.usage_limit || key?.key_usage_limit, fallback);
}

/** 服务端 Key 列表规范化（用于回填已提交配置）。 */
export function normalizeWebSearchKeys(
  keys: unknown,
  providers: unknown,
  fallbackUsageLimit: number,
  now: number = Date.now(),
): WebSearchKeyView[] {
  if (!Array.isArray(keys)) return [];
  const normalizedProviders = normalizeWebSearchProviders(providers);
  const fallback = normalizePositiveInteger(fallbackUsageLimit, DEFAULT_WEB_SEARCH_KEY_USAGE_LIMIT);
  return keys.map((item, index) => {
    const raw = asRecord(item) ?? {};
    const usageLimit = normalizePositiveInteger(
      raw.usage_limit || raw.key_usage_limit,
      fallback,
    );
    const rawId = raw.id;
    const id = typeof rawId === "string" && rawId ? rawId : null;
    const rawClientId = raw.client_id;
    const clientId = id
      ? "saved-" + id
      : (typeof rawClientId === "string" && rawClientId) || "new-" + index + "-" + now;
    return {
      client_id: clientId,
      id,
      provider: normalizeWebSearchProvider(raw.provider, normalizedProviders),
      key: String(raw.key || raw.api_key || ""),
      enabled: raw.enabled !== false,
      usage_count: normalizeNonNegativeInteger(raw.usage_count, 0),
      usage_limit: usageLimit,
      key_usage_limit: usageLimit,
    } satisfies WebSearchKeyView;
  });
}

/** 服务端配置规范化（页面「已提交配置」的唯一入口）。 */
export function normalizeWebSearchConfig(
  data: WebSearchConfigDto | null | undefined,
  now: number = Date.now(),
): WebSearchConfigView {
  const providers = normalizeWebSearchProviders(data?.providers);
  const defaultKeyUsageLimit = normalizePositiveInteger(
    data?.default_key_usage_limit || data?.key_usage_limit,
    DEFAULT_WEB_SEARCH_KEY_USAGE_LIMIT,
  );
  return {
    mode: normalizeWebSearchMode(data?.mode),
    strict: normalizeWebSearchStrict(data?.strict),
    providers,
    default_key_usage_limit: defaultKeyUsageLimit,
    keys: normalizeWebSearchKeys(data?.keys || [], providers, defaultKeyUsageLimit, now),
  };
}

/** 默认配置（加载完成前的占位）。 */
export function defaultWebSearchConfig(): WebSearchConfigView {
  return {
    mode: DEFAULT_WEB_SEARCH_MODE,
    strict: true,
    providers: [DEFAULT_WEB_SEARCH_PROVIDER],
    default_key_usage_limit: DEFAULT_WEB_SEARCH_KEY_USAGE_LIMIT,
    keys: [],
  };
}

/** 复制配置，避免保存失败时误改已提交对象。 */
export function cloneWebSearchConfig(config: WebSearchConfigView): WebSearchConfigView {
  return {
    mode: config.mode,
    strict: config.strict,
    providers: [...config.providers],
    default_key_usage_limit: config.default_key_usage_limit,
    keys: config.keys.map((key) => ({ ...key })),
  };
}

/** 构建保存载荷；Key 为空时按序号报错（保持既有中文文案）。 */
export function buildWebSearchSavePayload(config: WebSearchConfigView): WebSearchSavePayload {
  const defaultUsageLimit = defaultWebSearchKeyUsageLimit(config);
  const keys = config.keys.map((item) => {
    const usageLimit = webSearchKeyUsageLimit(item, defaultUsageLimit);
    return {
      id: item.id || undefined,
      provider: normalizeWebSearchProvider(item.provider, config.providers),
      key: String(item.key || "").trim(),
      enabled: item.enabled !== false,
      usage_count: normalizeNonNegativeInteger(item.usage_count, 0),
      usage_limit: usageLimit,
    } satisfies WebSearchSavePayload["keys"][number];
  });
  const emptyIndex = keys.findIndex((item) => !item.key);
  if (emptyIndex !== -1) throw new Error("第 " + (emptyIndex + 1) + " 个 Web Search Key 不能为空");
  return {
    mode: normalizeWebSearchMode(config.mode),
    strict: normalizeWebSearchStrict(config.strict),
    keys,
  };
}

/** 构建导出文件内容。 */
export function buildWebSearchExportPayload(
  config: WebSearchConfigView,
  exportedAt: string,
): WebSearchExportPayload {
  const defaultUsageLimit = defaultWebSearchKeyUsageLimit(config);
  return {
    exported_at: exportedAt,
    type: "web_search",
    mode: normalizeWebSearchMode(config.mode),
    strict: normalizeWebSearchStrict(config.strict),
    key_usage_limit: config.default_key_usage_limit,
    keys: config.keys.map((item) => ({
      provider: item.provider,
      key: item.key,
      enabled: item.enabled,
      usage_count: item.usage_count,
      usage_limit: webSearchKeyUsageLimit(item, defaultUsageLimit),
    })),
  };
}

/** 解析并校验导入文件，返回导入载荷（校验失败抛错，不触碰已提交配置）。 */
export function buildWebSearchImportPayload(
  text: string,
  fallbackKeyUsageLimit: number,
): WebSearchImportPayload {
  const parsed: unknown = JSON.parse(text);
  const record = asRecord(parsed);
  if (!record || !Array.isArray(record.keys)) {
    throw new Error("导入文件格式不正确：缺少 keys 数组");
  }
  if (!record.mode) {
    throw new Error("导入文件格式不正确：缺少 mode");
  }
  const fallback = normalizePositiveInteger(
    fallbackKeyUsageLimit,
    DEFAULT_WEB_SEARCH_KEY_USAGE_LIMIT,
  );
  const rawLimit = record.key_usage_limit;
  const keyUsageLimit =
    rawLimit === undefined || rawLimit === null
      ? fallback
      : normalizePositiveInteger(rawLimit, fallback);
  return {
    mode: normalizeWebSearchMode(record.mode),
    strict: normalizeWebSearchStrict(record.strict),
    key_usage_limit: keyUsageLimit,
    keys: record.keys,
  };
}

/** 新增 Key 的抽屉草稿。 */
export function defaultWebSearchKeyDraft(
  providers: unknown,
  fallbackUsageLimit: number,
): WebSearchKeyDraft {
  const usageLimit = normalizePositiveInteger(
    fallbackUsageLimit,
    DEFAULT_WEB_SEARCH_KEY_USAGE_LIMIT,
  );
  return {
    client_id: "",
    id: null,
    provider: normalizeWebSearchProvider(undefined, providers),
    key: "",
    enabled: true,
    usage_count: 0,
    usage_limit: usageLimit,
    key_usage_limit: usageLimit,
  };
}

/** 由已提交行生成抽屉草稿（纯函数，不修改传入对象）。 */
export function assignWebSearchKeyDraft(
  key: WebSearchKeyView | null | undefined,
  providers: unknown,
  fallbackUsageLimit: number,
): WebSearchKeyDraft {
  const base = defaultWebSearchKeyDraft(providers, fallbackUsageLimit);
  const usageLimit = webSearchKeyUsageLimit(key, fallbackUsageLimit);
  return {
    ...base,
    client_id: key?.client_id ?? "",
    id: key?.id ?? null,
    provider: normalizeWebSearchProvider(key?.provider, providers),
    key: String(key?.key || ""),
    enabled: key?.enabled !== false,
    usage_count: normalizeNonNegativeInteger(key?.usage_count, 0),
    usage_limit: usageLimit,
    key_usage_limit: usageLimit,
  };
}

/** 由抽屉草稿构建待保存 Key；校验失败抛出既有中文文案。 */
export function buildWebSearchKeyFromDraft(
  draft: WebSearchKeyDraft,
  providers: unknown,
  now: number = Date.now(),
): WebSearchKeyView {
  const provider = normalizeWebSearchProvider(draft.provider, providers);
  const key = String(draft.key || "").trim();
  if (!key) throw new Error("Web Search Key 不能为空");
  const usageCount = normalizeNonNegativeInteger(draft.usage_count, -1);
  if (usageCount < 0) throw new Error("已用次数必须是大于等于 0 的整数");
  const usageLimit = normalizePositiveInteger(draft.usage_limit || draft.key_usage_limit, 0);
  if (!usageLimit) throw new Error("单 Key 调用上限必须大于 0");
  return {
    client_id: draft.client_id || createWebSearchClientId(now),
    id: draft.id || null,
    provider,
    key,
    enabled: draft.enabled !== false,
    usage_count: usageCount,
    usage_limit: usageLimit,
    key_usage_limit: usageLimit,
  };
}

/** 已启用且未超限的 Key 数量。 */
export function countEnabledWebSearchKeys(
  keys: WebSearchKeyView[],
  fallbackUsageLimit: number,
): number {
  return keys.filter(
    (key) =>
      key.enabled !== false &&
      Number(key.usage_count || 0) < webSearchKeyUsageLimit(key, fallbackUsageLimit),
  ).length;
}

/** 累计调用次数。 */
export function sumWebSearchUsage(keys: WebSearchKeyView[]): number {
  return keys.reduce((total, key) => total + Number(key.usage_count || 0), 0);
}

/** 测试结果合并回已提交行：只更新服务端返回的用量等字段，保留明文 Key。 */
export function applyWebSearchTestKeyResult(
  keys: WebSearchKeyView[],
  testedKey: WebSearchKeyDto | null | undefined,
  providers: unknown,
  fallbackUsageLimit: number,
): WebSearchKeyView[] {
  if (!testedKey?.id) return keys;
  const index = keys.findIndex((key) => key.id === testedKey.id);
  if (index === -1) return keys;
  const normalized = normalizeWebSearchKeys([testedKey], providers, fallbackUsageLimit)[0];
  if (!normalized) return keys;
  normalized.key = keys[index].key;
  const next = keys.slice();
  next[index] = normalized;
  return next;
}

/** test-key 响应规范化。 */
export function normalizeWebSearchTestResult(
  result: WebSearchTestKeyResponsePayload | null | undefined,
  providers: unknown,
  fallbackUsageLimit: number,
): WebSearchTestResultView | null {
  if (!result || typeof result !== "object") return null;
  const key = result.key
    ? normalizeWebSearchKeys([result.key], providers, fallbackUsageLimit)[0] ?? null
    : null;
  return {
    ok: result.ok === true,
    duration_ms: typeof result.duration_ms === "number" ? result.duration_ms : null,
    key,
    result: result.result,
    error: typeof result.error === "string" ? result.error : undefined,
  };
}

/** 测试结果展示文案（保持既有格式）。 */
export function formatWebSearchTestResult(
  result: WebSearchTestResultView | null | undefined,
): string {
  if (!result) return "";
  const payload = asRecord(result.result);
  const summary = asRecord(payload?.summary) ?? {};
  if (result.ok === false) {
    const error = result.error || payload?.error || summary.error || asRecord(payload?.raw)?.error;
    return error ? String(error) : "Web Search 请求失败";
  }
  const answer = String(summary.answer || asRecord(payload?.raw)?.answer || "").trim();
  const rows = Array.isArray(summary.results) ? summary.results : [];
  const links = rows
    .map((item, index) => {
      const row = asRecord(item);
      const title = String(row?.title || row?.url || "结果 " + (index + 1)).trim();
      const url = String(row?.url || "").trim();
      return url ? index + 1 + ". " + title + "\n" + url : index + 1 + ". " + title;
    })
    .join("\n");
  return [answer || "Web Search 已返回结果。", links].filter(Boolean).join("\n\n");
}

/** 明文 Key 掩码（保持既有样式）。 */
export function maskWebSearchKey(value: unknown): string {
  const key = String(value || "").trim();
  if (!key) return "-";
  if (key.length <= 8) return "*".repeat(key.length);
  return key.slice(0, 4) + "*".repeat(Math.min(16, key.length - 8)) + key.slice(-4);
}

/** 毫秒展示。 */
export function displayMs(value: unknown): string {
  return value === null || value === undefined ? "-" : String(value) + " ms";
}

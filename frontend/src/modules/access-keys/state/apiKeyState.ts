// API Key 页面的纯业务逻辑：载荷构造、导入解析与统计。
// 不依赖 Vue / Element Plus，可直接用 Vitest 单测。

import type {
  AccessApiKey,
  ApiKeyCreatePayload,
  ApiKeyImportItem,
  ApiKeyUpdatePayload,
} from "../api/apiKeys";

export interface ApiKeyExportPayload {
  exported_at: string;
  type: "api_keys";
  keys: Array<{
    owner_username: string;
    name: string;
    key: string;
    enabled: boolean;
  }>;
}

export interface ApiKeyCreateDraft {
  owner_username?: string;
  name?: string;
}

export interface ApiKeySummary {
  total: number;
  enabledCount: number;
  lastUsedAt: number;
}

export type ApiKeyImportParseResult =
  | { ok: true; keys: ApiKeyImportItem[] }
  | { ok: false; error: string };

/**
 * 构造导出文件内容。
 *
 * 与既有行为一致：导出包含明文 key（列表接口通常返回空串，只有本机保存过明文时才有值），
 * 因此提示文案需要提醒「含明文，请妥善保管」。
 */
export function buildApiKeyExportPayload(
  keys: AccessApiKey[],
  exportedAt: string = new Date().toISOString(),
): ApiKeyExportPayload {
  return {
    exported_at: exportedAt,
    type: "api_keys",
    keys: keys.map((item) => ({
      owner_username: item.owner_username || "",
      name: item.name || "",
      key: item.key || "",
      enabled: item.enabled !== false,
    })),
  };
}

/**
 * 解析导入文件文本。
 *
 * 兼容两种历史格式：`{ keys: [...] }` 与裸数组 `[...]`。
 * 解析失败返回错误文案而不是抛异常，由调用方提示并保证已提交数据不变。
 */
export function parseApiKeyImportText(text: string): ApiKeyImportParseResult {
  let parsed: unknown;
  try {
    parsed = JSON.parse(text);
  } catch (error) {
    return {
      ok: false,
      error: error instanceof Error ? error.message : "导入文件不是合法的 JSON",
    };
  }

  const rawKeys = Array.isArray(parsed)
    ? parsed
    : parsed && typeof parsed === "object" && Array.isArray((parsed as { keys?: unknown }).keys)
      ? ((parsed as { keys: unknown[] }).keys)
      : null;

  if (!rawKeys) {
    return { ok: false, error: "导入文件格式不正确：缺少 keys 数组" };
  }

  // 与后端导入逻辑保持一致：null 条目直接忽略（旧实现依赖后端过滤 null）。
  return { ok: true, keys: rawKeys.filter((item) => item !== null).map(normalizeImportItem) };
}

function normalizeImportItem(raw: unknown): ApiKeyImportItem {
  const item = (raw !== null && typeof raw === "object" ? raw : {}) as Record<string, unknown>;
  return {
    owner_username: typeof item.owner_username === "string" ? item.owner_username : undefined,
    name: typeof item.name === "string" ? item.name : "",
    key: typeof item.key === "string" ? item.key : "",
    enabled: item.enabled !== false,
  };
}

/** 构造创建请求：普通用户不能指定归属用户，超管留空时也交给后端默认归属自己。 */
export function buildCreateApiKeyPayload(
  draft: ApiKeyCreateDraft,
  isSuperadmin: boolean,
): ApiKeyCreatePayload {
  const payload: ApiKeyCreatePayload = { name: draft.name ?? "" };
  if (isSuperadmin && draft.owner_username) {
    payload.owner_username = draft.owner_username;
  }
  return payload;
}

/** 启停请求：把当前状态取反。 */
export function buildToggleApiKeyPayload(enabled: boolean | undefined): ApiKeyUpdatePayload {
  return { enabled: enabled === false };
}

/** 统计卡片：总数、启用数、最近使用时间戳。 */
export function summarizeApiKeys(keys: AccessApiKey[]): ApiKeySummary {
  const lastUsedAt = keys
    .map((item) => Number(item.last_used_at || 0))
    .filter((value) => value > 0)
    .sort((left, right) => right - left)[0] ?? 0;

  return {
    total: keys.length,
    enabledCount: keys.filter((item) => item.enabled !== false).length,
    lastUsedAt,
  };
}

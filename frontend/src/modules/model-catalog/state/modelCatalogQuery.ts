import type { ModelInfoListParams } from "../api/modelCatalog";

/**
 * 模型目录列表的 URL 视图状态（页码 / 每页数量 / 供应商 / 搜索 / 启用状态）。
 *
 * 这里只有纯函数：解析 route.query、序列化回 route.query、构造列表请求参数、
 * 分页切片。页面与组合式逻辑只负责调用，便于 node:test / Vitest 直接覆盖。
 */

export const MODEL_CATALOG_PROVIDER_ALL = "all";
export const MODEL_CATALOG_PAGE_SIZES = [25, 50, 100] as const;
export const MODEL_CATALOG_DEFAULT_PAGE_SIZE = MODEL_CATALOG_PAGE_SIZES[0];
export const MODEL_CATALOG_DEFAULT_PAGE = 1;

/** 可分享的筛选条件（不含分页）。 */
export interface ModelCatalogFilters {
  query: string;
  enabled: boolean | null;
}

/** 可分享的完整视图状态。 */
export interface ModelCatalogQueryState extends ModelCatalogFilters {
  provider: string;
  page: number;
  pageSize: number;
}

/** vue-router 的 LocationQuery 兼容形态（值为字符串或字符串数组）。 */
export type ModelCatalogRawQuery = Record<string, string | (string | null)[] | null | undefined>;

const CATALOG_QUERY_KEYS = ["query", "enabled", "provider", "page", "pageSize"] as const;

export function createModelCatalogQueryState(
  overrides: Partial<ModelCatalogQueryState> = {},
): ModelCatalogQueryState {
  return {
    provider: MODEL_CATALOG_PROVIDER_ALL,
    query: "",
    enabled: null,
    page: MODEL_CATALOG_DEFAULT_PAGE,
    pageSize: MODEL_CATALOG_DEFAULT_PAGE_SIZE,
    ...overrides,
  };
}

function firstParam(raw: ModelCatalogRawQuery[string]): string | null {
  if (Array.isArray(raw)) {
    const first = raw.find((value) => value !== null && value !== "");
    return first == null ? null : String(first);
  }
  if (raw === null || raw === undefined) return null;
  return String(raw);
}

export function parseEnabledParam(value: string | null | undefined): boolean | null {
  if (value === "true") return true;
  if (value === "false") return false;
  return null;
}

export function parsePageParam(value: string | null | undefined): number {
  const parsed = Number(value);
  if (!Number.isInteger(parsed) || parsed < 1) return MODEL_CATALOG_DEFAULT_PAGE;
  return parsed;
}

export function parsePageSizeParam(value: string | null | undefined): number {
  const parsed = Number(value);
  return (MODEL_CATALOG_PAGE_SIZES as readonly number[]).includes(parsed)
    ? parsed
    : MODEL_CATALOG_DEFAULT_PAGE_SIZE;
}

export function normalizeProviderParam(value: string | null | undefined): string {
  const code = String(value ?? "").trim();
  return code ? code : MODEL_CATALOG_PROVIDER_ALL;
}

/** 从 route.query 恢复视图状态；非法值回退到默认值。 */
export function parseModelCatalogQuery(raw: ModelCatalogRawQuery | null | undefined): ModelCatalogQueryState {
  const source = raw ?? {};
  return {
    provider: normalizeProviderParam(firstParam(source.provider)),
    query: (firstParam(source.query) ?? "").trim(),
    enabled: parseEnabledParam(firstParam(source.enabled)),
    page: parsePageParam(firstParam(source.page)),
    pageSize: parsePageSizeParam(firstParam(source.pageSize)),
  };
}

/** 序列化为 route.query 片段；默认值不写入 URL，保持地址简洁。 */
export function toModelCatalogQuery(state: ModelCatalogQueryState): Record<string, string> {
  const query: Record<string, string> = {};
  const provider = normalizeProviderParam(state.provider);
  if (provider !== MODEL_CATALOG_PROVIDER_ALL) query.provider = provider;
  const keyword = String(state.query ?? "").trim();
  if (keyword) query.query = keyword;
  if (state.enabled === true) query.enabled = "true";
  else if (state.enabled === false) query.enabled = "false";
  const page = Math.max(MODEL_CATALOG_DEFAULT_PAGE, Math.trunc(Number(state.page)) || MODEL_CATALOG_DEFAULT_PAGE);
  if (page !== MODEL_CATALOG_DEFAULT_PAGE) query.page = String(page);
  if (state.pageSize !== MODEL_CATALOG_DEFAULT_PAGE_SIZE) query.pageSize = String(state.pageSize);
  return query;
}

/** 只取模型目录自己的 query 键，便于与目标状态比较、避免路由替换死循环。 */
export function pickModelCatalogQuery(raw: ModelCatalogRawQuery | null | undefined): Record<string, string> {
  return toModelCatalogQuery(parseModelCatalogQuery(raw));
}

export function sameModelCatalogQuery(
  left: Record<string, string>,
  right: Record<string, string>,
): boolean {
  const leftKeys = Object.keys(left).sort();
  const rightKeys = Object.keys(right).sort();
  if (leftKeys.length !== rightKeys.length) return false;
  return leftKeys.every((key, index) => key === rightKeys[index] && left[key] === right[key]);
}

export function sameModelCatalogQueryState(
  left: ModelCatalogQueryState,
  right: ModelCatalogQueryState,
): boolean {
  return (
    left.provider === right.provider &&
    left.query === right.query &&
    left.enabled === right.enabled &&
    left.page === right.page &&
    left.pageSize === right.pageSize
  );
}

/** 合并路由 query：保留非模型目录的其它参数。 */
export function buildModelCatalogRouteQuery(
  current: ModelCatalogRawQuery | null | undefined,
  state: ModelCatalogQueryState,
): Record<string, string> {
  const next: Record<string, string> = {};
  for (const [key, raw] of Object.entries(current ?? {})) {
    if ((CATALOG_QUERY_KEYS as readonly string[]).includes(key)) continue;
    const value = firstParam(raw);
    if (value !== null && value !== "") next[key] = value;
  }
  return { ...next, ...toModelCatalogQuery(state) };
}

/** 构造 /model-infos 查询参数：空值不下发，交由 HTTP 客户端跳过。 */
export function buildModelInfoListParams(
  state: Pick<ModelCatalogQueryState, "query" | "provider" | "enabled">,
): ModelInfoListParams {
  const params: ModelInfoListParams = {};
  const keyword = String(state.query ?? "").trim();
  if (keyword) params.query = keyword;
  const provider = normalizeProviderParam(state.provider);
  if (provider !== MODEL_CATALOG_PROVIDER_ALL) params.provider = provider;
  if (state.enabled === true || state.enabled === false) params.enabled = state.enabled;
  return params;
}

export function modelCatalogPageCount(totalItems: number, pageSize: number): number {
  const size = Math.max(1, Math.trunc(Number(pageSize)) || 1);
  return Math.max(1, Math.ceil(Math.max(0, Number(totalItems) || 0) / size));
}

/** 页码越界时收敛到有效范围（列表刷新/删除后仍能停在同一页）。 */
export function clampModelCatalogPage(page: number, totalItems: number, pageSize: number): number {
  const totalPages = modelCatalogPageCount(totalItems, pageSize);
  const current = Math.max(1, Math.trunc(Number(page)) || 1);
  return Math.min(current, totalPages);
}

/** 客户端分页切片（后端返回完整筛选结果，页面只做切片展示）。 */
export function paginateModels<T>(items: readonly T[], page: number, pageSize: number): T[] {
  const size = Math.max(1, Math.trunc(Number(pageSize)) || 1);
  const current = Math.max(1, Math.trunc(Number(page)) || 1);
  const start = (current - 1) * size;
  return items.slice(start, start + size);
}

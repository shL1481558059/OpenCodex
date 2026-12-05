/**
 * 日志页可分享视图状态 <-> route query 的纯序列化函数。
 *
 * 进入 ?page=3&size=50&range=24h&field=request_id&request_id=xxx&model=... 的往返
 * 必须无损；刷新、浏览器前进/后退都依赖这一对函数恢复筛选与页码。
 * 只使用短键名，但保持含义稳定，避免把整份筛选对象塞进 URL。
 */

import {
  LOG_FILTER_KEYS,
  LOG_QUICK_IDENTIFIER_FIELDS,
  LOG_TIME_PRESET_OPTIONS,
  cloneLogFilters,
  createDefaultLogFilters,
  hasLogFilterValue,
  isSameLogFilters,
  normalizeLogFilterValue,
  resolveLogTimePresetRange,
  type LogFilterState,
  type LogQuickIdentifierField,
  type LogTimePreset
} from "./logFilters";

export const DEFAULT_LOG_PAGE = 1;
export const DEFAULT_LOG_PAGE_SIZE = 20;
/** 表格页大小选项；URL 里出现其它值时回退默认值。 */
export const LOG_PAGE_SIZE_OPTIONS = [20, 50, 100, 200] as const;

/** 快捷标识字段允许出现父日志 ID（「查看父日志/同请求子日志」链路会用到）。 */
const QUERY_IDENTIFIER_FIELDS: readonly string[] = LOG_QUICK_IDENTIFIER_FIELDS;

const PRESET_VALUES: readonly string[] = LOG_TIME_PRESET_OPTIONS.map((item) => item.value);

/** 一次视图快照：页面组合层用它和 URL 双向同步。 */
export interface LogQuerySnapshot {
  page: number;
  pageSize: number;
  timePreset: LogTimePreset;
  identifierField: LogQuickIdentifierField;
  filters: LogFilterState;
}

export type LogRouteQuery = Record<string, unknown>;

function firstQueryValue(value: unknown): string {
  if (Array.isArray(value)) {
    const first = value.find((item) => item !== null && item !== undefined && item !== "");
    return first === undefined ? "" : String(first);
  }
  if (value === null || value === undefined) return "";
  return String(value);
}

function parsePositiveInt(value: unknown): number | null {
  const text = firstQueryValue(value).trim();
  if (!text) return null;
  const parsed = Number(text);
  if (!Number.isFinite(parsed) || !Number.isInteger(parsed) || parsed < 1) return null;
  return parsed;
}

function parseEpochMillis(value: unknown): number | null {
  const text = firstQueryValue(value).trim();
  if (!text) return null;
  const parsed = Number(text);
  return Number.isFinite(parsed) && parsed > 0 ? parsed : null;
}

function normalizePageSize(value: unknown): number {
  const parsed = parsePositiveInt(value);
  if (parsed === null) return DEFAULT_LOG_PAGE_SIZE;
  return (LOG_PAGE_SIZE_OPTIONS as readonly number[]).includes(parsed) ? parsed : DEFAULT_LOG_PAGE_SIZE;
}

function normalizeTimePreset(value: unknown): LogTimePreset {
  const text = firstQueryValue(value);
  return (PRESET_VALUES as readonly string[]).includes(text) ? (text as LogTimePreset) : "default";
}

function normalizeIdentifierField(value: unknown): LogQuickIdentifierField {
  const text = firstQueryValue(value);
  return QUERY_IDENTIFIER_FIELDS.includes(text) ? (text as LogQuickIdentifierField) : "request_id";
}

/**
 * 解析 route query。非法/缺失值一律回退到默认值：
 * 自定义时间不合法时回退到默认时间窗，避免分享出去的坏链接让页面空白。
 */
export function parseLogsQuery(query: LogRouteQuery = {}, now: number = Date.now()): LogQuerySnapshot {
  const page = parsePositiveInt(query.page) ?? DEFAULT_LOG_PAGE;
  const pageSize = normalizePageSize(query.size);
  let timePreset = normalizeTimePreset(query.range);
  const identifierField = normalizeIdentifierField(query.field);

  const filters = createDefaultLogFilters(now);
  if (timePreset === "custom") {
    const customFrom = parseEpochMillis(query.from);
    const customTo = parseEpochMillis(query.to);
    if (customFrom !== null && customTo !== null && customFrom < customTo) {
      filters.created_from = new Date(customFrom);
      filters.created_to = new Date(customTo);
    } else {
      // 坏链接回退默认时间窗，避免分享出去的页面空白。
      timePreset = "default";
    }
  }
  if (timePreset !== "custom") {
    const range = resolveLogTimePresetRange(timePreset, now);
    if (range) {
      filters.created_from = range[0];
      filters.created_to = range[1];
    }
  }

  for (const key of LOG_FILTER_KEYS) {
    if (key === "created_from" || key === "created_to") continue;
    const value = firstQueryValue(query[key]);
    if (value !== "") filters[key] = value;
  }

  return { page, pageSize, timePreset, identifierField, filters };
}

/** 由当前视图状态生成快照（复制时间对象，避免响应式对象被外部改动）。 */
export function buildLogQuerySnapshot(
  filters: LogFilterState,
  page: number,
  pageSize: number,
  timePreset: LogTimePreset,
  identifierField: LogQuickIdentifierField
): LogQuerySnapshot {
  return {
    page,
    pageSize,
    timePreset,
    identifierField,
    filters: cloneLogFilters(filters)
  };
}

/**
 * 序列化为 route query。默认值省略，让常见链接保持干净：
 * page=1 / size=20 / range=default / field=request_id 都不出现。
 */
export function toLogsQuery(snapshot: LogQuerySnapshot): Record<string, string> {
  const query: Record<string, string> = {};
  if (snapshot.page !== DEFAULT_LOG_PAGE) query.page = String(snapshot.page);
  if (snapshot.pageSize !== DEFAULT_LOG_PAGE_SIZE) query.size = String(snapshot.pageSize);
  if (snapshot.timePreset !== "default") query.range = snapshot.timePreset;
  if (snapshot.timePreset === "custom") {
    const from = snapshot.filters.created_from?.getTime();
    const to = snapshot.filters.created_to?.getTime();
    if (Number.isFinite(from)) query.from = String(from);
    if (Number.isFinite(to)) query.to = String(to);
  }
  if (snapshot.identifierField !== "request_id") query.field = snapshot.identifierField;
  for (const key of LOG_FILTER_KEYS) {
    if (key === "created_from" || key === "created_to") continue;
    const value = normalizeLogFilterValue(key, snapshot.filters[key]);
    if (value !== null && hasLogFilterValue(snapshot.filters[key])) query[key] = value;
  }
  return query;
}

/** 两份快照是否完全等价（含时间范围毫秒值）。 */
export function isSameLogQuerySnapshot(a: LogQuerySnapshot, b: LogQuerySnapshot): boolean {
  return (
    a.page === b.page &&
    a.pageSize === b.pageSize &&
    a.timePreset === b.timePreset &&
    a.identifierField === b.identifierField &&
    isSameLogFilters(a.filters, b.filters)
  );
}

/**
 * 只比较「可分享状态」：非 custom preset 的起止时间是首次解析时按当前时间
 * 重新锚定的派生值，不参与比较（否则每次提交 URL 都会被误判为外部变化而重复加载）。
 * custom preset 的 from/to 属于用户输入，必须比较。
 */
export function isSameSharedLogQuery(a: LogQuerySnapshot, b: LogQuerySnapshot): boolean {
  if (
    a.page !== b.page ||
    a.pageSize !== b.pageSize ||
    a.timePreset !== b.timePreset ||
    a.identifierField !== b.identifierField
  ) {
    return false;
  }
  if (a.timePreset === "custom") {
    if (a.filters.created_from?.getTime() !== b.filters.created_from?.getTime()) return false;
    if (a.filters.created_to?.getTime() !== b.filters.created_to?.getTime()) return false;
  }
  return LOG_FILTER_KEYS.filter(
    (key) => key !== "created_from" && key !== "created_to"
  ).every(
    (key) => normalizeLogFilterValue(key, a.filters[key]) === normalizeLogFilterValue(key, b.filters[key])
  );
}

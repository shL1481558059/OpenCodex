/**
 * 请求日志筛选的纯业务状态与转换。
 *
 * 这里不依赖 Vue，便于用单元测试固定「草稿/已应用筛选」「URL 序列化」
 * 「列表与统计的查询参数」等规则。视图只负责把这些函数接到响应式状态上。
 */

export type LogTimePreset = "default" | "1h" | "6h" | "24h" | "7d" | "custom";

export interface LogTimePresetOption {
  value: LogTimePreset;
  label: string;
  hours?: number;
}

export const LOG_TIME_PRESET_OPTIONS: readonly LogTimePresetOption[] = [
  { value: "default", label: "前后 3 小时" },
  { value: "1h", label: "最近 1 小时", hours: 1 },
  { value: "6h", label: "最近 6 小时", hours: 6 },
  { value: "24h", label: "最近 24 小时", hours: 24 },
  { value: "7d", label: "最近 7 天", hours: 24 * 7 },
  { value: "custom", label: "自定义时间" }
];

/** 快捷标识字段：既是筛选键，也是「更多筛选」里互斥的关联链路字段。 */
export type LogIdentifierField =
  | "request_id"
  | "conversation_key"
  | "conversation_turn_id"
  | "conversation_window_id"
  | "previous_response_id";

export const LOG_IDENTIFIER_FIELD_OPTIONS: readonly { value: LogIdentifierField; label: string }[] = [
  { value: "request_id", label: "请求 ID" },
  { value: "conversation_key", label: "会话键" },
  { value: "conversation_turn_id", label: "Turn ID" },
  { value: "conversation_window_id", label: "窗口 ID" },
  { value: "previous_response_id", label: "上一响应" }
];

export const LOG_IDENTIFIER_FIELDS: readonly LogIdentifierField[] = LOG_IDENTIFIER_FIELD_OPTIONS.map(
  (item) => item.value
);

/**
 * 「快捷标识」筛选字段。除常规标识字段外，查看同请求子日志时会切换到父日志 ID，
 * 因此快捷标识允许 parent_request_log_id（历史行为，下拉选项仍只展示常规字段）。
 */
export type LogQuickIdentifierField = LogIdentifierField | "parent_request_log_id";

export const LOG_QUICK_IDENTIFIER_FIELDS: readonly LogQuickIdentifierField[] = [
  ...LOG_IDENTIFIER_FIELDS,
  "parent_request_log_id"
];

/** 请求日志可筛选字段，顺序决定筛选 chip 的展示顺序。 */
export interface LogFilterState {
  created_from: Date | null;
  created_to: Date | null;
  request_id: string;
  conversation_key: string;
  parent_request_log_id: string;
  conversation_turn_id: string;
  conversation_window_id: string;
  previous_response_id: string;
  model: string;
  channel_id: string;
  owner_username: string;
  api_key_id: string;
  status_code: string;
  path: string;
  request_status: string;
  request_type: string;
}

/** 除时间之外的筛选键（时间单独由 preset/custom 表达）。 */
export type LogTextFilterKey = Exclude<keyof LogFilterState, "created_from" | "created_to">;

export const LOG_FILTER_KEYS: readonly (keyof LogFilterState)[] = [
  "created_from",
  "created_to",
  "request_id",
  "conversation_key",
  "parent_request_log_id",
  "conversation_turn_id",
  "conversation_window_id",
  "previous_response_id",
  "model",
  "channel_id",
  "owner_username",
  "api_key_id",
  "status_code",
  "path",
  "request_status",
  "request_type"
];

/** 高级筛选面板中可一键清空的字段。 */
export const LOG_ADVANCED_FILTER_KEYS: readonly string[] = [
  ...LOG_IDENTIFIER_FIELDS,
  "path",
  "request_type",
  "status_code",
  "owner_username",
  "api_key_id"
];

export const LOG_FILTER_CHIP_LABELS: Record<string, string> = {
  request_id: "请求 ID",
  parent_request_log_id: "父日志",
  conversation_key: "会话键",
  conversation_turn_id: "Turn ID",
  conversation_window_id: "窗口 ID",
  previous_response_id: "上一响应",
  model: "模型",
  channel_id: "渠道",
  owner_username: "用户",
  api_key_id: "Key",
  status_code: "状态码",
  path: "路径",
  request_status: "状态",
  request_type: "日志类型"
};

/** 默认前后 3 小时的窗口：既覆盖旧日志回看，也包含刚刚写入的日志。 */
export function buildDefaultLogTimeRange(now: number = Date.now()): [Date, Date] {
  const threeHours = 3 * 60 * 60 * 1000;
  return [new Date(now - threeHours), new Date(now + threeHours)];
}

export function buildRecentLogTimeRange(hours: number, now: number = Date.now()): [Date, Date] {
  return [new Date(now - hours * 60 * 60 * 1000), new Date(now)];
}

export function createDefaultLogFilters(now: number = Date.now()): LogFilterState {
  const [createdFrom, createdTo] = buildDefaultLogTimeRange(now);
  return {
    created_from: createdFrom,
    created_to: createdTo,
    request_id: "",
    conversation_key: "",
    parent_request_log_id: "",
    conversation_turn_id: "",
    conversation_window_id: "",
    previous_response_id: "",
    model: "",
    channel_id: "",
    owner_username: "",
    api_key_id: "",
    status_code: "",
    path: "",
    request_status: "",
    request_type: ""
  };
}

export function cloneLogFilters(source: LogFilterState): LogFilterState {
  const next = { ...source };
  next.created_from = source.created_from ? new Date(source.created_from.getTime()) : null;
  next.created_to = source.created_to ? new Date(source.created_to.getTime()) : null;
  return next;
}

/** 解析时间范围 preset；custom 没有预设范围，返回 null。 */
export function resolveLogTimePresetRange(
  preset: LogTimePreset,
  now: number = Date.now()
): [Date, Date] | null {
  if (preset === "default") return buildDefaultLogTimeRange(now);
  const option = LOG_TIME_PRESET_OPTIONS.find((item) => item.value === preset);
  return option?.hours ? buildRecentLogTimeRange(option.hours, now) : null;
}

/** 把 preset 对应的时间范围写入目标筛选对象（原地修改，供响应式对象使用）。 */
export function applyLogTimePreset(
  target: LogFilterState,
  preset: LogTimePreset,
  now: number = Date.now()
): void {
  const range = resolveLogTimePresetRange(preset, now);
  if (!range) return;
  target.created_from = range[0];
  target.created_to = range[1];
}

/** 自定义时间范围必须两端齐全且开始早于结束。 */
export function isCustomLogTimeRangeValid(filters: LogFilterState): boolean {
  const from = filters.created_from ? filters.created_from.getTime() : NaN;
  const to = filters.created_to ? filters.created_to.getTime() : NaN;
  if (!Number.isFinite(from) || !Number.isFinite(to)) return false;
  return from < to;
}

/** 写入文本筛选值（created_from/to 之外的键都是 string）。 */
export function setTextFilterValue(filters: LogFilterState, key: string, value: string): void {
  (filters as unknown as Record<string, string>)[key] = value;
}

export function hasLogFilterValue(value: unknown): boolean {
  return value !== "" && value !== null && value !== undefined;
}

/**
 * 筛选值归一化为后端查询字符串：
 * - 空值 -> null（调用方跳过）；
 * - 时间字段 Date/毫秒 -> 秒级时间戳字符串；
 * - 其它 -> String(value)。
 */
export function normalizeLogFilterValue(key: string, value: unknown): string | null {
  if (value === "" || value === null || value === undefined) return null;
  if (key === "created_from" || key === "created_to") {
    const parsed = Number(value);
    return Number.isFinite(parsed) ? String(parsed / 1000) : null;
  }
  return String(value);
}

/** 日志列表查询参数（页码/页大小 + 全部筛选）。 */
export function buildLogListParams(
  filters: LogFilterState,
  page: number,
  pageSize: number
): Record<string, string> {
  const params: Record<string, string> = {
    page: String(page),
    page_size: String(pageSize)
  };
  for (const key of LOG_FILTER_KEYS) {
    const normalized = normalizeLogFilterValue(key, filters[key]);
    if (normalized !== null) params[key] = normalized;
  }
  return params;
}

/** 统计查询参数：range=custom + start/end + 非时间筛选。 */
export function buildLogStatsParams(filters: LogFilterState): Record<string, string> {
  const params: Record<string, string> = { range: "custom" };
  const start = normalizeLogFilterValue("created_from", filters.created_from);
  const end = normalizeLogFilterValue("created_to", filters.created_to);
  if (start !== null) params.start = start;
  if (end !== null) params.end = end;
  for (const key of LOG_FILTER_KEYS) {
    if (key === "created_from" || key === "created_to") continue;
    const normalized = normalizeLogFilterValue(key, filters[key]);
    if (normalized !== null) params[key] = normalized;
  }
  return params;
}

/** 两个筛选对象是否等价（时间按毫秒比较，文本按归一化值比较）。 */
export function isSameLogFilters(a: LogFilterState, b: LogFilterState): boolean {
  return LOG_FILTER_KEYS.every(
    (key) => normalizeLogFilterValue(key, a[key]) === normalizeLogFilterValue(key, b[key])
  );
}

/** 筛选签名：用于丢弃「筛选已变化」时返回的旧下拉选项/建议。 */
export function logFilterSignature(filters: LogFilterState): string {
  return LOG_FILTER_KEYS.map(
    (key) => key + "=" + (normalizeLogFilterValue(key, filters[key]) ?? "")
  ).join("&");
}

/** 已应用筛选的 chip 列表（不含时间，时间由 preset 表达）。 */
export function buildLogFilterChips(
  filters: LogFilterState,
  formatValue: (key: string, value: unknown) => string = (_key, value) => String(value)
): { key: string; label: string }[] {
  return LOG_FILTER_KEYS.filter(
    (key) => key !== "created_from" && key !== "created_to" && hasLogFilterValue(filters[key])
  ).map((key) => ({
    key,
    label: (LOG_FILTER_CHIP_LABELS[key] || key) + ": " + formatValue(key, filters[key])
  }));
}

/** 「更多筛选」中已生效条数（不含快捷标识字段与时间 preset）。 */
export function countAdvancedFilters(
  filters: LogFilterState,
  identifierField: string,
  timePreset: LogTimePreset
): number {
  const count = LOG_ADVANCED_FILTER_KEYS.filter(
    (key) => key !== identifierField && hasLogFilterValue(filters[key as LogTextFilterKey])
  ).length;
  return count + (timePreset === "custom" ? 1 : 0);
}

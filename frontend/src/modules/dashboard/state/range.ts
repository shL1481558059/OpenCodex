import type { DashboardRangeKey, StatsQueryParams } from "../types";

/**
 * 仪表盘时间范围：URL 状态与请求参数的唯一解析/序列化入口。
 *
 * 约定：
 * - URL query 使用 `range` 表示预设范围；`custom` 时额外携带 `start`/`end`（Unix 秒）。
 * - 页面内部统一使用毫秒时间戳（与 el-date-picker 的 `value-format="x"` 对齐）。
 * - 解析函数对非法/缺失参数返回可用默认值，保证分享链接刷新后总能落到一个有效范围。
 */

export const DASHBOARD_RANGE_KEYS: readonly DashboardRangeKey[] = ["1h", "6h", "24h", "7d", "30d", "custom"];

export const DASHBOARD_RANGE_OPTIONS: readonly { label: string; value: DashboardRangeKey }[] = [
  { label: "1 小时", value: "1h" },
  { label: "6 小时", value: "6h" },
  { label: "24 小时", value: "24h" },
  { label: "7 天", value: "7d" },
  { label: "30 天", value: "30d" },
  { label: "自定义", value: "custom" },
];

export const DEFAULT_DASHBOARD_RANGE: DashboardRangeKey = "1h";

/** 自定义范围缺省窗口：最近 1 小时。 */
export const DEFAULT_CUSTOM_RANGE_SPAN_MS = 60 * 60 * 1000;

/** 解析后的仪表盘时间范围（scope 内为毫秒）。 */
export interface DashboardRangeState {
  range: DashboardRangeKey;
  customStart: number | null;
  customEnd: number | null;
}

/** 路由 query 的宽泛输入（vue-router 的 LocationQuery 可直接传入）。 */
export type DashboardQueryInput = Record<string, unknown>;

export function isDashboardRangeKey(value: unknown): value is DashboardRangeKey {
  return typeof value === "string" && (DASHBOARD_RANGE_KEYS as readonly string[]).includes(value);
}

function readQueryValue(value: unknown): unknown {
  return Array.isArray(value) ? value[0] : value;
}

function readSeconds(value: unknown): number | null {
  const raw = readQueryValue(value);
  if (raw === null || raw === undefined || raw === "") return null;
  const parsed = Number(raw);
  if (!Number.isFinite(parsed) || parsed <= 0) return null;
  return Math.floor(parsed);
}

/** 默认自定义范围：最近 1 小时（毫秒）。 */
export function defaultCustomRange(nowMs: number = Date.now()): [number, number] {
  return [nowMs - DEFAULT_CUSTOM_RANGE_SPAN_MS, nowMs];
}

/** 毫秒时间戳是否构成有效区间。 */
export function isValidCustomRange(startMs: number | null | undefined, endMs: number | null | undefined): boolean {
  if (startMs === null || startMs === undefined || endMs === null || endMs === undefined) return false;
  return Number.isFinite(startMs) && Number.isFinite(endMs) && startMs > 0 && startMs < endMs;
}

/**
 * 解析 URL query 为时间范围状态。
 *
 * `range=custom` 但 start/end 缺失或逆序时回退到默认最近一小时窗口，
 * 保证刷新/分享链接永远能恢复到一个可查询的范围。
 */
export function parseDashboardQuery(
  query: DashboardQueryInput | null | undefined,
  nowMs: number = Date.now(),
): DashboardRangeState {
  const rawRange = readQueryValue(query?.range);
  const range = isDashboardRangeKey(rawRange) ? rawRange : DEFAULT_DASHBOARD_RANGE;
  if (range !== "custom") return { range, customStart: null, customEnd: null };

  const startSeconds = readSeconds(query?.start);
  const endSeconds = readSeconds(query?.end);
  if (startSeconds !== null && endSeconds !== null && startSeconds < endSeconds) {
    return { range, customStart: startSeconds * 1000, customEnd: endSeconds * 1000 };
  }

  const [start, end] = defaultCustomRange(nowMs);
  return { range, customStart: start, customEnd: end };
}

/** 序列化时间范围为可写入路由的 query（秒级）。 */
export function toDashboardQuery(state: DashboardRangeState): Record<string, string> {
  if (state.range !== "custom") return { range: state.range };
  if (!isValidCustomRange(state.customStart, state.customEnd)) return { range: state.range };
  return {
    range: state.range,
    start: String(Math.floor((state.customStart as number) / 1000)),
    end: String(Math.floor((state.customEnd as number) / 1000)),
  };
}

/** 生成 `/stats` 请求参数（custom 才携带 start/end 秒）。 */
export function toStatsQuery(state: DashboardRangeState): StatsQueryParams {
  const params: StatsQueryParams = { range: state.range };
  if (state.range === "custom" && isValidCustomRange(state.customStart, state.customEnd)) {
    params.start = Math.floor((state.customStart as number) / 1000);
    params.end = Math.floor((state.customEnd as number) / 1000);
  }
  return params;
}

/** 校验自定义范围草稿，返回统一提示文案；合法返回 null。 */
export function validateCustomRange(startMs: number | null | undefined, endMs: number | null | undefined): string | null {
  if (startMs === null || startMs === undefined || endMs === null || endMs === undefined) return null;
  if (!Number.isFinite(startMs) || !Number.isFinite(endMs)) return "请选择完整的时间范围";
  if (startMs >= endMs) return "开始时间必须早于结束时间";
  return null;
}

/**
 * 选择预设范围时生成下一个状态；切换到 custom 时保留已有自定义窗口，
 * 没有有效窗口则回退到默认最近一小时。
 */
export function selectDashboardRange(
  current: DashboardRangeState,
  next: DashboardRangeKey,
  nowMs: number = Date.now(),
): DashboardRangeState {
  if (next !== "custom") return { range: next, customStart: null, customEnd: null };
  if (isValidCustomRange(current.customStart, current.customEnd)) {
    return { range: "custom", customStart: current.customStart, customEnd: current.customEnd };
  }
  const [start, end] = defaultCustomRange(nowMs);
  return { range: "custom", customStart: start, customEnd: end };
}

/** 两个时间范围状态是否相同（用于路由同步去抖，避免 replace 循环）。 */
export function isSameDashboardRange(left: DashboardRangeState, right: DashboardRangeState): boolean {
  return (
    left.range === right.range &&
    left.customStart === right.customStart &&
    left.customEnd === right.customEnd
  );
}

/** 把路由 query 中属于仪表盘的键剥离，仅保留其它参数（用于 replace 时合并）。 */
export function stripDashboardQuery(query: DashboardQueryInput | null | undefined): Record<string, string> {
  const rest: Record<string, string> = {};
  for (const [key, raw] of Object.entries(query ?? {})) {
    if (key === "range" || key === "start" || key === "end") continue;
    const value = readQueryValue(raw);
    if (typeof value === "string" && value !== "") rest[key] = value;
  }
  return rest;
}

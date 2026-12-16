/**
 * 仪表盘纯格式化函数。
 *
 * 这些函数只依赖入参（时间相关的 `nowMs` 可注入），便于单测；
 * 页面/组件只负责把服务端数据传进来。
 */

import {
  formatChannelScopedModel,
  type ChannelScopedModelInput,
} from "@/shared/utils/modelDisplay";

const DASHBOARD_TIME_ZONE = "Asia/Shanghai";
const DASHBOARD_TIME_OFFSET = "+08:00";
const TIME_ZONE_SUFFIX_RE = /(?:Z|[+-]\d{2}:?\d{2})$/i;
const DATE_LABEL_RANGES = new Set(["7d", "30d", "custom"]);

const dashboardTimeFormatter = new Intl.DateTimeFormat("en-US", {
  timeZone: DASHBOARD_TIME_ZONE,
  month: "2-digit",
  day: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
  hour12: false,
  hourCycle: "h23",
});

/** 整数千分位；空值按 0 处理（与旧实现一致）。 */
export function formatInteger(value: unknown): string {
  return Math.round(Number(value || 0)).toLocaleString();
}

/** 小数保留最多两位的紧凑数字；整数走千分位。 */
export function formatCompactNumber(value: unknown): string {
  const number = Number(value || 0);
  if (Number.isInteger(number)) return formatInteger(number);
  return number.toLocaleString(undefined, { maximumFractionDigits: 2 });
}

/** 金额固定两位小数。 */
export function formatCurrencyNumber(value: unknown): string {
  return Number(value || 0).toLocaleString(undefined, {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
}

/**
 * 双币种金额（人民币/美元）；美元缺失时按汇率从人民币换算。
 * 汇率缺失时沿用旧实现的 7.25 兜底。
 */
export function formatDualCurrency(
  cnyValue: unknown,
  usdValue: unknown,
  currencyRate: unknown,
): string {
  const cny = Number(cnyValue ?? 0);
  const rate = Number(currencyRate || 7.25);
  const usd = Number(usdValue ?? cny / (rate || 7.25));
  return `¥${formatCurrencyNumber(cny)}/$${formatCurrencyNumber(usd)}`;
}

/** 入站模型展示文案：渠道作用域标识优先换成渠道名。 */
export function formatModelName(
  item: ChannelScopedModelInput | null | undefined,
): string {
  return formatChannelScopedModel(item);
}

/** 「模型 / 上游模型」展示文案。 */
export function formatModelPair(
  item: (ChannelScopedModelInput & { upstream_model?: string | null }) | null | undefined,
  channel?: Pick<ChannelScopedModelInput, "channel_id" | "channel_name"> | null,
): string {
  const model = formatModelName({
    model: item?.model,
    channel_id: channel?.channel_id ?? item?.channel_id,
    channel_name: channel?.channel_name ?? item?.channel_name,
  }) || "-";
  const upstreamModel = String(item?.upstream_model || "").trim() || "-";
  return `${model} / ${upstreamModel}`;
}

/**
 * 错误时间展示：1 分钟内显示秒级相对时间、1 小时内显示分钟级，再早显示日期时间。
 * 与服务端时间戳一致使用 Unix 秒。
 */
export function formatErrorTime(createdAt: unknown, nowMs: number = Date.now()): string {
  if (!createdAt) return "-";
  const date = new Date(Number(createdAt) * 1000);
  if (Number.isNaN(date.getTime())) return "-";
  const pad = (value: number): string => String(value).padStart(2, "0");
  const dateStr = `${date.getMonth() + 1}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
  const diffMs = nowMs - date.getTime();
  if (diffMs < 60_000) return `${Math.floor(diffMs / 1000)} 秒前`;
  if (diffMs < 3_600_000) return `${Math.floor(diffMs / 60_000)} 分钟前`;
  return dateStr;
}

/** 错误状态码语义色（4xx/5xx）。 */
export function errorStatusCodeClass(code: unknown): string {
  const statusCode = Number(code);
  if (!Number.isFinite(statusCode) || statusCode <= 0) return "";
  if (statusCode >= 500) return "dashboard-errors__code--5xx";
  if (statusCode >= 400) return "dashboard-errors__code--4xx";
  return "";
}

/** 解析后端返回的时间字符串（无时区时按 `Asia/Shanghai` 解释）。 */
export function parseDashboardTime(value: unknown): Date | null {
  const raw = String(value || "").trim();
  if (!raw) return null;
  const isoLike = raw.includes("T") ? raw : raw.replace(" ", "T");
  const normalized = TIME_ZONE_SUFFIX_RE.test(isoLike) ? isoLike : `${isoLike}${DASHBOARD_TIME_OFFSET}`;
  const date = new Date(normalized);
  return Number.isNaN(date.getTime()) ? null : date;
}

function fallbackDashboardTimeLabel(value: unknown, rangeKey: string): string {
  const text = String(value || "").replace("T", " ");
  if (DATE_LABEL_RANGES.has(rangeKey)) return text.length >= 16 ? text.slice(5, 16) : text;
  return text.length >= 16 ? text.slice(11, 16) : text;
}

/** 图表 X 轴时间标签：长范围带日期，短范围只显示时钟。 */
export function formatDashboardTimeLabel(value: unknown, rangeKey: string): string {
  const date = parseDashboardTime(value);
  if (!date) return fallbackDashboardTimeLabel(value, rangeKey);
  const parts = Object.fromEntries(
    dashboardTimeFormatter.formatToParts(date).map((part) => [part.type, part.value]),
  );
  const clock = `${parts.hour}:${parts.minute}`;
  if (DATE_LABEL_RANGES.has(rangeKey)) return `${parts.month}-${parts.day} ${clock}`;
  return clock;
}

/** 时间序列点 -> X 轴标签数组。 */
export function toTimeLabels(points: Array<{ time?: string | null }>, rangeKey: string): string[] {
  return points.map((point) => formatDashboardTimeLabel(point.time, rangeKey));
}

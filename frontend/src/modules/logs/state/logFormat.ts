/**
 * 日志页的纯展示转换：状态/类型文案、耗时/成本/Token 展示、JSON 解析与统计卡片。
 *
 * 视图只负责把这些字符串放进模板；所有分支规则由单元测试固定。
 * 统计卡片不含图标（Element Plus 图标是组件依赖），图标在视图按 key 映射。
 */

import { formatUnixSeconds } from "@/shared/utils/datetime";
import type { LogEventRecord, LogStatsSummary } from "../api/logs";

export const REQUEST_TYPE_LABELS: Record<string, string> = {
  main: "主请求",
  ocr: "OCR",
  attempt: "渠道尝试",
  diagnostic: "连接测试"
};

export function formatRequestType(value: unknown): string {
  const text = value === null || value === undefined ? "" : String(value);
  return REQUEST_TYPE_LABELS[text] ?? text;
}

export function requestTypeTagType(value: unknown): "warning" | "danger" | "primary" | "info" {
  if (value === "ocr") return "warning";
  if (value === "attempt") return "danger";
  if (value === "diagnostic") return "primary";
  return "info";
}

export const REQUEST_STATUS_LABELS: Record<string, string> = {
  queued: "排队中",
  processing: "处理中",
  success: "成功",
  failed: "失败",
  cancelled: "取消",
  success_with_retry: "成功（重试）"
};

export function formatRequestStatus(value: unknown): string {
  const text = value === null || value === undefined ? "" : String(value);
  return REQUEST_STATUS_LABELS[text] ?? (text || "-");
}

export function requestStatusTagType(
  value: unknown
): "info" | "warning" | "success" | "danger" {
  switch (value) {
    case "queued":
      return "info";
    case "processing":
      return "warning";
    case "success":
      return "success";
    case "failed":
      return "danger";
    case "cancelled":
      return "info";
    case "success_with_retry":
      return "warning";
    default:
      return "info";
  }
}

/** 状态列优先展示带重试语义的展示状态，无则回退到原始 request_status。 */
export function resolveDisplayStatus(row: LogEventRecord | null | undefined): string {
  if (!row) return "";
  return String(row.display_request_status || row.request_status || "");
}

/** 渠道诊断没有 API Key，用日志类型占位，便于在列表里直接认出连接测试。 */
export function formatApiKeyName(row: LogEventRecord | null | undefined): string {
  if (!row) return "";
  if (row.request_type === "diagnostic") return formatRequestType(row.request_type);
  const name = String(row.api_key_name || "").trim();
  if (name) return name;
  return row.api_key_id === null || row.api_key_id === undefined ? "" : "#" + String(row.api_key_id);
}

export function formatChannelName(row: LogEventRecord | null | undefined): string {
  if (!row) return "";
  const name = String(row.channel_name || "").trim();
  if (name) return name;
  return row.channel_id ? String(row.channel_id) : "";
}

export function formatInboundModel(row: LogEventRecord | null | undefined): string {
  const model = String(row?.model || "").trim();
  const match = /^ocxp-channel-([^/]+)\/(.+)$/.exec(model);
  if (!match) return model;
  const channelId = String(row?.channel_id || "").trim();
  const normalizeChannelId = (value: string) => value.replaceAll("-", "").toLowerCase();
  if (channelId && normalizeChannelId(match[1]) !== normalizeChannelId(channelId)) return model;
  const channelName = String(row?.channel_name || "").trim();
  return channelName ? channelName + "/" + match[2] : match[2];
}

export function formatTime(timestamp: unknown): string {
  return formatUnixSeconds(timestamp as number | string | null | undefined);
}

export function formatTimeOrDash(timestamp: unknown): string {
  return formatTime(timestamp) || "-";
}

/** 耗时展示：1 秒内用毫秒，超过 1 秒用秒并保留 1~2 位小数。 */
export function formatLatencyValue(value: unknown): string {
  if (value === null || value === undefined) return "-";
  const number = Number(value);
  if (!Number.isFinite(number)) return "-";
  return number < 1000 ? Math.round(number) + " ms" : (number / 1000).toFixed(number >= 10000 ? 1 : 2) + " s";
}

export function formatTokenSummary(row: LogEventRecord | null | undefined): string {
  return (
    "入 " + (row?.input_tokens || 0) +
    " / 缓 " + (row?.cached_tokens || 0) +
    " / 出 " + (row?.output_tokens || 0)
  );
}

export interface PricingPhaseTag {
  label: string;
  type: "success" | "warning";
}

export const PRICING_PHASE_TAGS: Record<string, PricingPhaseTag> = {
  off_peak: { label: "谷", type: "success" },
  peak: { label: "峰", type: "warning" }
};

export function pricingPhaseTag(row: LogEventRecord | null | undefined): PricingPhaseTag | null {
  const phase = row?.pricing_phase;
  if (!phase) return null;
  return PRICING_PHASE_TAGS[String(phase)] ?? null;
}

/** 成本展示：币种缺省 USD，符号按币种选择，保留 6 位小数（沿用旧展示）。 */
export function formatCost(value: unknown, currency?: string | null): string {
  const number = Number(value || 0);
  const code = String(currency || "USD").toUpperCase();
  const symbol = code === "CNY" ? "¥" : "$";
  return symbol + number.toFixed(6) + " " + code;
}

export function formatJson(value: unknown): string {
  return JSON.stringify(value, null, 2);
}

/** 把存储的 JSON 字符串格式化为可复制的文本；非 JSON 原样返回。 */
export function formatStoredJson(value: unknown): string {
  if (value === null || value === undefined || value === "") return "";
  if (typeof value === "string") {
    try {
      return formatJson(JSON.parse(value));
    } catch {
      return value;
    }
  }
  return formatJson(value);
}

/** 解析存储的 JSON 供 vue-json-pretty 渲染；解析失败原样返回。 */
export function parseStoredJson(value: unknown): unknown {
  if (value === null || value === undefined || value === "") return "";
  if (typeof value === "string") {
    try {
      return JSON.parse(value);
    } catch {
      return value;
    }
  }
  return value;
}

/** 表格列自定义取值（非自定义渲染的列）。 */
export function formatLogCell(
  row: LogEventRecord,
  column: { key: string; prop?: string },
): string {
  const columnKey = column.key;
  const columnProp = column.prop;
  switch (columnKey) {
    case "created_at":
      return formatTime(row.created_at);
    case "api_key_id":
      return formatApiKeyName(row);
    case "channel_id":
      return formatChannelName(row);
    case "cost":
      return formatCost(row.cost, row.cost_currency);
    default: {
      const value = columnProp ? row[columnProp] : "";
      return value === null || value === undefined ? "" : String(value);
    }
  }
}

export function formatInteger(value: unknown): string {
  return Math.round(Number(value || 0)).toLocaleString();
}

export function formatCompactNumber(value: unknown): string {
  const number = Number(value || 0);
  if (Number.isInteger(number)) return formatInteger(number);
  return number.toLocaleString(undefined, { maximumFractionDigits: 2 });
}

export function formatCurrencyNumber(value: unknown): string {
  return Number(value || 0).toLocaleString(undefined, {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2
  });
}

/** 人民币/美元双币种展示；美元缺失时按汇率换算。 */
export function formatDualCurrency(
  cnyValue: unknown,
  usdValue: unknown,
  currencyRate?: number
): string {
  const cny = Number(cnyValue ?? 0);
  const rate = Number(currencyRate || 7.25);
  const usd = Number(usdValue ?? cny / (rate || 7.25));
  return "¥" + formatCurrencyNumber(cny) + "/$" + formatCurrencyNumber(usd);
}

export function createDefaultStatsSummary(): Required<LogStatsSummary> {
  return {
    request_count: 0,
    success_count: 0,
    recent_1h_request_count: 0,
    input_tokens: 0,
    cached_tokens: 0,
    output_tokens: 0,
    total_tokens: 0,
    recent_1h_tokens: 0,
    cost: 0,
    recent_1h_cost: 0,
    cost_cny: 0,
    cost_usd: 0,
    recent_1h_cost_cny: 0,
    recent_1h_cost_usd: 0,
    rpm: 0,
    tpm: 0
  };
}

export const LOG_SUMMARY_CARD_KEYS = ["requests", "concurrency", "tokens", "cost", "throughput"] as const;
export type LogSummaryCardKey = (typeof LOG_SUMMARY_CARD_KEYS)[number];
export type LogSummaryCardTone = "blue" | "cyan" | "green" | "red";

export interface LogSummaryMetric {
  key: "rpm" | "tpm";
  label: string;
  value: string;
  unit: string;
}

export interface LogSummaryCardModel {
  key: LogSummaryCardKey;
  title: string;
  value: string;
  meta: string;
  tone: LogSummaryCardTone;
  metrics?: LogSummaryMetric[];
}

/** 历史统计与当前并发独立传入，避免把实时计数当作历史筛选结果。 */
export function buildLogSummaryCards(
  inputSummary: Partial<LogStatsSummary> | null | undefined,
  currencyRate?: number,
  concurrency?: { count: number | null; status: string }
): LogSummaryCardModel[] {
  const summary = { ...createDefaultStatsSummary(), ...(inputSummary || {}) };
  const count = concurrency?.count;
  return [
    {
      key: "requests",
      title: "总请求数",
      value: formatInteger(summary.request_count),
      meta: "成功: " + formatInteger(summary.success_count) + "  近 1 小时: " + formatInteger(summary.recent_1h_request_count),
      tone: "blue"
    },
    {
      key: "concurrency",
      title: "当前并发数",
      value: typeof count === "number" && Number.isSafeInteger(count) && count >= 0
        ? formatInteger(count)
        : "--",
      meta: concurrency?.status ?? "连接中",
      tone: "cyan"
    },
    {
      key: "tokens",
      title: "总 TOKEN 数",
      value: formatInteger(summary.total_tokens),
      meta:
        "输入: " + formatInteger(summary.input_tokens) +
        "  缓存: " + formatInteger(summary.cached_tokens) +
        "  输出: " + formatInteger(summary.output_tokens),
      tone: "cyan"
    },
    {
      key: "cost",
      title: "总计费",
      value: formatDualCurrency(summary.cost_cny ?? summary.cost, summary.cost_usd, currencyRate),
      meta: "近 1 小时: " + formatDualCurrency(
        summary.recent_1h_cost_cny ?? summary.recent_1h_cost,
        summary.recent_1h_cost_usd,
        currencyRate
      ),
      tone: "green"
    },
    {
      key: "throughput",
      title: "RPM / TPM",
      value: formatCompactNumber(summary.rpm) + " / " + formatCompactNumber(summary.tpm),
      meta: "请求/分钟 / Token/分钟",
      tone: "green",
      metrics: [
        { key: "rpm", label: "RPM", value: formatCompactNumber(summary.rpm), unit: "请求/分钟" },
        { key: "tpm", label: "TPM", value: formatCompactNumber(summary.tpm), unit: "Token/分钟" },
      ]
    }
  ];
}

/** 下拉选项值：对象取 id，否则原样字符串化。 */
export function readOptionValue(item: unknown): string {
  if (item && typeof item === "object" && "id" in item) {
    const id = (item as { id?: unknown }).id;
    return id === null || id === undefined ? "" : String(id);
  }
  return String(item ?? "");
}

/** 渠道下拉文案：名称优先，回退渠道 ID。 */
export function formatChannelOptionLabel(item: unknown): string {
  if (item && typeof item === "object") {
    const name = String((item as { name?: unknown }).name || "").trim();
    return name || readOptionValue(item);
  }
  return String(item ?? "");
}

/** Key 下拉文案：名称优先，回退 #id。 */
export function formatApiKeyOptionLabel(item: unknown): string {
  if (item && typeof item === "object") {
    const name = String((item as { name?: unknown }).name || "").trim();
    return name || "#" + readOptionValue(item);
  }
  const value = readOptionValue(item);
  return value ? "#" + value : "";
}


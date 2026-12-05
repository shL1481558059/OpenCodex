import type {
  StatsErrorDistributionItem,
  StatsModelDistributionItem,
  StatsPoint,
  StatsResponse,
  StatsSummary,
} from "../types";
import { formatCompactNumber, formatDualCurrency, formatInteger } from "./format";

/**
 * 统计响应的本地归一化与汇总卡片模型。
 *
 * 页面只信任 `/stats` 的部分字段，这里统一补齐默认值，
 * 让图表和卡片在首屏/请求失败时仍能渲染空状态（与旧实现一致）。
 */

export interface DashboardStats {
  range: string;
  start: string;
  end: string;
  granularityMinutes: number;
  currencyRate: number;
  summary: StatsSummary;
  points: StatsPoint[];
  modelDistribution: StatsModelDistributionItem[];
  errorDistribution: StatsErrorDistributionItem[];
}

/** 汇总默认值。 */
export function createDefaultSummary(): StatsSummary {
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
    tpm: 0,
  };
}

/** 空统计数据（首屏占位）。 */
export function createDefaultStats(range = "1h"): DashboardStats {
  return {
    range,
    start: "",
    end: "",
    granularityMinutes: 1,
    currencyRate: 7.25,
    summary: createDefaultSummary(),
    points: [],
    modelDistribution: [],
    errorDistribution: [],
  };
}

/** 归一化 `/stats` 响应；缺失字段按默认值兜底。 */
export function normalizeStatsResponse(
  data: StatsResponse | null | undefined,
  fallbackRange = "1h",
): DashboardStats {
  const defaults = createDefaultStats(fallbackRange);
  if (!data) return defaults;
  return {
    range: data.range || fallbackRange,
    start: data.start || "",
    end: data.end || "",
    granularityMinutes: data.granularity_minutes || 1,
    currencyRate: data.currency_rate || 7.25,
    summary: { ...createDefaultSummary(), ...(data.summary || {}) },
    points: Array.isArray(data.points) ? data.points : [],
    modelDistribution: Array.isArray(data.model_distribution) ? data.model_distribution : [],
    errorDistribution: Array.isArray(data.error_distribution) ? data.error_distribution : [],
  };
}

/** 汇总卡片模型（图标由展示组件按 `iconName` 映射）。 */
export interface SummaryCard {
  key: "requests" | "tokens" | "cost" | "rpm" | "tpm";
  title: string;
  value: string;
  meta: string;
  tone: "blue" | "cyan" | "green" | "red";
  iconName: "data-line" | "box" | "coin" | "timer" | "lightning";
}

/** 生成 5 张汇总卡片（标题/文案与旧页面保持一致）。 */
export function buildSummaryCards(summary: StatsSummary, currencyRate: number): SummaryCard[] {
  return [
    {
      key: "requests",
      title: "总请求数",
      value: formatInteger(summary.request_count),
      meta: `成功: ${formatInteger(summary.success_count)}  近 1 小时: ${formatInteger(summary.recent_1h_request_count)}`,
      tone: "blue",
      iconName: "data-line",
    },
    {
      key: "tokens",
      title: "总 TOKEN 数",
      value: formatInteger(summary.total_tokens),
      meta: `输入: ${formatInteger(summary.input_tokens)}  缓存: ${formatInteger(summary.cached_tokens)}  输出: ${formatInteger(summary.output_tokens)}`,
      tone: "cyan",
      iconName: "box",
    },
    {
      key: "cost",
      title: "总计费",
      value: formatDualCurrency(summary.cost_cny ?? summary.cost, summary.cost_usd, currencyRate),
      meta: `近 1 小时: ${formatDualCurrency(summary.recent_1h_cost_cny ?? summary.recent_1h_cost, summary.recent_1h_cost_usd, currencyRate)}`,
      tone: "green",
      iconName: "coin",
    },
    {
      key: "rpm",
      title: "RPM",
      value: formatCompactNumber(summary.rpm),
      meta: "每分钟请求数",
      tone: "green",
      iconName: "timer",
    },
    {
      key: "tpm",
      title: "TPM",
      value: formatCompactNumber(summary.tpm),
      meta: "每分钟 Token 数",
      tone: "red",
      iconName: "lightning",
    },
  ];
}

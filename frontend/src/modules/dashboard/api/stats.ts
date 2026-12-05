import { request } from "@/shared/http/client";
import type {
  StatsErrorDistributionItem,
  StatsModelDistributionItem,
  StatsPoint,
  StatsQueryParams,
  StatsResponse,
  StatsSummary,
} from "../types";

/**
 * 仪表盘统计领域 API。
 *
 * 参数统一走 `request` 的 `query` 选项（`buildQuery` 会跳过空值），
 * 调用方不需要手工拼接 URL；每个函数都支持传入 `AbortSignal` 以便切换范围/离开页面时取消。
 */

function statsQuery(params: StatsQueryParams): Record<string, unknown> {
  return { range: params.range, start: params.start, end: params.end };
}

/** 聚合统计（汇总 + 时间序列 + 模型/错误分布）。 */
export function getStats(params: StatsQueryParams, signal?: AbortSignal): Promise<StatsResponse> {
  return request<StatsResponse>("/stats", { query: statsQuery(params), signal });
}

/** 仅汇总卡片数据。 */
export function getStatsSummary(params: StatsQueryParams, signal?: AbortSignal): Promise<StatsSummary> {
  return request<StatsSummary>("/stats/summary", { query: statsQuery(params), signal });
}

/** 仅时间序列数据。 */
export function getStatsTimeseries(params: StatsQueryParams, signal?: AbortSignal): Promise<StatsPoint[]> {
  return request<StatsPoint[]>("/stats/timeseries", { query: statsQuery(params), signal });
}

/** 仅模型分布数据。 */
export function getStatsModelDistribution(
  params: StatsQueryParams,
  signal?: AbortSignal,
): Promise<StatsModelDistributionItem[]> {
  return request<StatsModelDistributionItem[]>("/stats/model-distribution", {
    query: statsQuery(params),
    signal,
  });
}

/** 仅错误分布数据。 */
export function getStatsErrorDistribution(
  params: StatsQueryParams,
  signal?: AbortSignal,
): Promise<StatsErrorDistributionItem[]> {
  return request<StatsErrorDistributionItem[]>("/stats/error-distribution", {
    query: statsQuery(params),
    signal,
  });
}

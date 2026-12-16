/**
 * 仪表盘领域类型。
 *
 * 只描述本模块消费的服务端响应（与后端 Observability DTO 的 `JsonPropertyName` 对齐），
 * 页面与组合式逻辑都从这里取类型，避免在 SFC 里出现裸对象。
 */

/** 统计时间范围键，与后端 `/stats?range=` 取值一致。 */
export type DashboardRangeKey = "1h" | "6h" | "24h" | "7d" | "30d" | "custom";

/** `/stats` 请求参数；start/end 为 Unix 秒，仅 custom 范围携带。 */
export interface StatsQueryParams {
  range: string;
  start?: number;
  end?: number;
}

/** 统计汇总。 */
export interface StatsSummary {
  request_count: number;
  success_count: number;
  recent_1h_request_count: number;
  input_tokens: number;
  cached_tokens: number;
  output_tokens: number;
  total_tokens: number;
  recent_1h_tokens: number;
  cost: number;
  recent_1h_cost: number;
  cost_cny: number;
  cost_usd: number;
  recent_1h_cost_cny: number;
  recent_1h_cost_usd: number;
  rpm: number;
  tpm: number;
}

/** 时间序列单点。 */
export interface StatsPoint {
  time: string;
  cost: number;
  cost_cny?: number;
  cost_usd?: number;
  input_tokens: number;
  cached_tokens: number;
  output_tokens: number;
  avg_ttft_ms: number | null;
  cache_hit_rate: number | null;
  rpm: number;
}

/** 模型分布项。 */
export interface StatsModelDistributionItem {
  model: string;
  count: number;
}

/** 错误分布项。 */
export interface StatsErrorDistributionItem {
  channel_id: string;
  channel_name: string;
  status_code: number;
  count: number;
}

/** `/stats` 响应。 */
export interface StatsResponse {
  range: string;
  start: string;
  end: string;
  granularity_minutes: number;
  currency_rate: number;
  summary: StatsSummary;
  points: StatsPoint[];
  model_distribution: StatsModelDistributionItem[];
  error_distribution: StatsErrorDistributionItem[];
}

/** 请求队列中的模型对。 */
export interface ActiveChannelQueueModel {
  model: string;
  upstream_model: string;
  processing_count: number;
}

/** 请求队列中的渠道项。 */
export interface ActiveChannelQueueItem {
  channel_id: string;
  channel_name: string;
  processing_count: number;
  models: ActiveChannelQueueModel[];
}

/** `/monitor/active-channels` 与对应 SSE 事件的响应。 */
export interface ActiveChannelQueueResponse {
  generated_at: string;
  channels: ActiveChannelQueueItem[];
}

/** 近期错误摘要（`/monitor/recent-errors` 列表项）。 */
export interface RecentErrorItem {
  id: string;
  created_at: number;
  model: string;
  upstream_model: string;
  channel_id: string;
  channel_name: string;
  status_code: number | null;
  error: string;
}

/** 错误详情弹窗只消费的日志详情字段。 */
export interface LogDetailResponse {
  id?: string;
  request_id?: string | null;
  created_at?: number | null;
  model?: string | null;
  upstream_model?: string | null;
  channel_id?: string | null;
  channel_name?: string | null;
  owner_username?: string | null;
  status_code?: number | null;
  duration_ms?: number | null;
  error?: string | null;
  upstream_response_body?: string | null;
  response_body?: string | null;
}

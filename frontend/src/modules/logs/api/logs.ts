import { request } from "@/shared/http/client";
import { createSseStream } from "@/shared/realtime/sseClient.js";

/** 日志列表 / 详情共享字段（后端 LogEventResponse）。 */
export interface LogEventRecord {
  id?: string | null;
  request_id?: string | null;
  created_at?: number | null;
  processing_started_at?: number | null;
  completed_at?: number | null;
  method?: string | null;
  path?: string | null;
  client_ip?: string | null;
  model?: string | null;
  upstream_model?: string | null;
  upstream_response_model?: string | null;
  channel_id?: string | null;
  channel_name?: string | null;
  request_type?: string;
  parent_request_log_id?: string | null;
  conversation_key?: string | null;
  conversation_turn_id?: string | null;
  conversation_window_id?: string | null;
  previous_response_id?: string | null;
  is_stream?: number;
  ttft_ms?: number | null;
  duration_ms?: number | null;
  status_code?: number | null;
  input_tokens?: number;
  cached_tokens?: number;
  output_tokens?: number;
  cost?: number;
  cost_currency?: string | null;
  pricing_phase?: string | null;
  owner_username?: string | null;
  api_key_id?: string | null;
  api_key_name?: string | null;
  error?: string | null;
  request_status?: string;
  display_request_status?: string | null;
  attempt_count?: number;
  failed_attempt_count?: number;
  [extra: string]: unknown;
}

/** 日志详情响应（后端 LogDetailResponse），额外包含存储的 JSON 片段。 */
export interface LogDetailRecord extends LogEventRecord {
  request_headers?: string | null;
  request_body?: string | null;
  upstream_request_body?: string | null;
  upstream_response_body?: string | null;
  response_body?: string | null;
  web_search_json?: string | null;
  ocr_json?: string | null;
}

export const LOG_DETAIL_CONTENT_TYPES = [
  "request_headers",
  "request_body",
  "upstream_request_body",
  "upstream_response_body",
  "response_body",
  "ocr_json",
  "web_search_json",
] as const;

export type LogDetailContentType = (typeof LOG_DETAIL_CONTENT_TYPES)[number];

export interface LogDetailContentRecord {
  type: LogDetailContentType;
  content: string | null;
}

/** 日志分页响应（后端 LogsPageResponse）。 */
export interface LogsPageResponse {
  events?: LogEventRecord[];
  total?: number;
  page?: number;
  page_size?: number;
}

/** 统计汇总（后端 StatsSummaryResponse）。 */
export interface LogStatsSummary {
  request_count?: number;
  success_count?: number;
  recent_1h_request_count?: number;
  input_tokens?: number;
  cached_tokens?: number;
  output_tokens?: number;
  total_tokens?: number;
  recent_1h_tokens?: number;
  cost?: number;
  recent_1h_cost?: number;
  cost_cny?: number;
  cost_usd?: number;
  recent_1h_cost_cny?: number;
  recent_1h_cost_usd?: number;
  rpm?: number;
  tpm?: number;
}

/** 过滤后的统计响应（后端 StatsResponse），日志页只消费 currency_rate/summary。 */
export interface LogStatsResponse {
  range?: string;
  start?: string;
  end?: string;
  granularity_minutes?: number;
  currency_rate?: number;
  summary?: Partial<LogStatsSummary>;
}

/** 后端通用下拉选项。 */
export interface SelectOptionRecord {
  id?: string | number | null;
  name?: string | null;
}

/** /log-filter-options 响应：字典键随 field 变化。 */
export interface LogFilterOptionsResponse {
  request_ids?: string[];
  conversation_keys?: string[];
  conversation_turn_ids?: string[];
  conversation_window_ids?: string[];
  previous_response_ids?: string[];
  models?: string[];
  channel_ids?: SelectOptionRecord[];
  owner_usernames?: string[];
  api_key_ids?: SelectOptionRecord[];
  paths?: string[];
  status_codes?: number[];
  [extra: string]: unknown;
}

/** 清除全部日志响应（后端 ClearLogsResponse）。 */
export interface ClearLogsResponse {
  deleted_logs?: number;
  deleted_content_refs?: number;
  deleted_content_blocks?: number;
  deleted_web_search_continuations?: number;
}

/** 日志接口查询参数：值为空时客户端会忽略该项。 */
export type LogQueryParams = Record<string, string | number | undefined>;

export function listLogs(params: LogQueryParams = {}, signal?: AbortSignal): Promise<LogsPageResponse> {
  return request<LogsPageResponse>("/logs", { query: params, signal });
}

export function getLogStats(params: LogQueryParams = {}, signal?: AbortSignal): Promise<LogStatsResponse> {
  return request<LogStatsResponse>("/stats", { query: params, signal });
}

export function getLogDetail(id: string | number, signal?: AbortSignal): Promise<LogDetailRecord> {
  return request<LogDetailRecord>("/logs/" + encodeURIComponent(String(id)), {
    query: { type: "metadata" },
    signal,
  });
}

export function getLogDetailContent(
  id: string | number,
  type: LogDetailContentType,
  signal?: AbortSignal,
): Promise<LogDetailContentRecord> {
  return request<LogDetailContentRecord>("/logs/" + encodeURIComponent(String(id)), {
    query: { type },
    signal,
  });
}

export function getLogFilterOptions(
  field: string,
  params: LogQueryParams = {},
  signal?: AbortSignal,
): Promise<LogFilterOptionsResponse> {
  return request<LogFilterOptionsResponse>("/log-filter-options", {
    query: { field, ...params },
    signal,
  });
}

/** 清空全部请求日志（前端按超管展示，后端二次校验）。 */
export function clearLogs(signal?: AbortSignal): Promise<ClearLogsResponse> {
  return request<ClearLogsResponse>("/logs", { method: "DELETE", signal });
}

// --- 筛选下拉的跨域业务选项 ---
// 这些接口分别属于模型目录 / 渠道 / Key / 用户域，但在此只是日志筛选的下拉数据源。
// 由日志模块 api 层自行声明，避免跨模块 import 其它模块的 api（依赖方向见 ARCHITECTURE.md）。

export function listModelFilterOptions(query = "", signal?: AbortSignal): Promise<SelectOptionRecord[]> {
  return request<SelectOptionRecord[]>("/model-infos/select-list", { query: { q: query }, signal });
}

export function listChannelFilterOptions(
  query = "",
  ownerUsername = "",
  signal?: AbortSignal,
): Promise<SelectOptionRecord[]> {
  return request<SelectOptionRecord[]>("/channels/select-list", {
    query: { q: query, owner_username: ownerUsername },
    signal,
  });
}

export function listApiKeyFilterOptions(
  query = "",
  ownerUsername = "",
  signal?: AbortSignal,
): Promise<SelectOptionRecord[]> {
  return request<SelectOptionRecord[]>("/api-keys/select-list", {
    query: { q: query, owner_username: ownerUsername },
    signal,
  });
}

export function listOwnerFilterOptions(signal?: AbortSignal): Promise<SelectOptionRecord[]> {
  return request<SelectOptionRecord[]>("/users/options", { signal });
}

/** 日志实时更新流：事件 logs 只表示有新日志，不携带业务数据。 */
export function createLogsStream(options: { onLogs: () => void }): ReturnType<typeof createSseStream> {
  return createSseStream({
    path: "/logs/stream",
    events: {
      logs: () => options.onLogs(),
    },
  });
}

export type CurrentConcurrencyStatus = "idle" | "connecting" | "live" | "disconnected";

/** 当前账号可见范围内的实时处理队列，不使用历史日志筛选参数。 */
export function createCurrentConcurrencyStream(options: {
  onQueue: (payload: unknown) => void;
  onStatus: (status: CurrentConcurrencyStatus) => void;
}): ReturnType<typeof createSseStream> {
  return createSseStream({
    path: "/monitor/active-channels/stream",
    events: { queue: options.onQueue },
    onStatus: options.onStatus,
  });
}

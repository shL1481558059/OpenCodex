import {
  applyChannelTestStreamEvent,
  createChannelTestState,
  finalizeChannelTestResult,
  formatChannelTestResult
} from "./channelTestState.js";
import { normalizeModels } from "./channelValues";
import type { Channel, ChannelModelMapping } from "../api/channels";

/** 渠道诊断 SSE 事件（命名事件 + 解析后的 data）。 */
export interface ChannelTestEvent {
  event?: string;
  data?: unknown;
  [key: string]: unknown;
}

/** 渠道测试结果状态机。 */
export type ChannelTestPhase = "connecting" | "streaming" | "success" | "error";

/** 单项渠道诊断结果。 */
export interface ChannelTestResult {
  phase: ChannelTestPhase;
  response: { output_text?: string; [key: string]: unknown };
  details: Record<string, unknown> | null;
  raw_events: unknown[];
  hasReceivedEvent: boolean;
  error: string;
  body: unknown;
  duration_ms?: number;
}

/** POST /test-channel/stream 请求体。 */
export interface ChannelTestRequest {
  channel_id: string;
  model: string;
  input: string;
  max_output_tokens: number;
}

/** 批量诊断行状态。 */
export type ChannelBulkTestStatus = "pending" | "running" | "success" | "error" | "cancelled";

/** 批量诊断行里的渠道快照。 */
export interface ChannelBulkTestChannel {
  id?: string;
  name?: string;
  type?: string;
  enabled?: boolean;
  models?: ChannelModelMapping[];
}

/** 批量诊断行。 */
export interface ChannelBulkTestRow {
  key: string;
  channel: ChannelBulkTestChannel;
  model: string;
  modelOptions: string[];
  status: ChannelBulkTestStatus;
  result: ChannelTestResult;
  runToken?: number;
}

/** 批量诊断汇总。 */
export interface BulkTestSummary {
  total: number;
  pending: number;
  running: number;
  success: number;
  error: number;
  cancelled: number;
}

/** 新建一个空的测试结果。 */
export function createEmptyTestResult(): ChannelTestResult {
  return createChannelTestState() as ChannelTestResult;
}

/** 把流式事件应用到测试结果（原地修改）。 */
export function applyTestStreamEvent(result: ChannelTestResult, event: ChannelTestEvent): void {
  applyChannelTestStreamEvent(result, event);
}

/** 流结束后的收尾（补齐 phase / output_text）。 */
export function finalizeTestResult(result: ChannelTestResult): void {
  finalizeChannelTestResult(result);
}

/** 构建失败结果（单项与批量共用；批量保留已收到的事件）。 */
export function createTestErrorResult(
  message: string,
  options: {
    durationMs?: number;
    rawEvents?: unknown[];
    hasReceivedEvent?: boolean;
  } = {}
): ChannelTestResult {
  return {
    phase: "error",
    error: message,
    duration_ms: options.durationMs,
    response: { output_text: "" },
    details: null,
    raw_events: options.rawEvents ?? [],
    hasReceivedEvent: options.hasReceivedEvent === true,
    body: null
  };
}

/** 构建单项测试请求。 */
export function buildChannelTestRequest(
  channelId: string,
  model: string,
  prompt: string,
  maxOutputTokens: number
): ChannelTestRequest {
  return {
    channel_id: channelId,
    model,
    input: prompt,
    max_output_tokens: maxOutputTokens
  };
}

/** 从渠道生成批量诊断行。 */
export function createBulkTestRow(channel: Channel, index: number): ChannelBulkTestRow {
  const testChannel: ChannelBulkTestChannel = {
    id: channel?.id,
    name: channel?.name,
    type: channel?.type,
    enabled: channel?.enabled !== false,
    models: normalizeModels(channel?.models)
  };
  const modelOptions = (testChannel.models || []).map((item) => item.model);
  return {
    key: `${testChannel.id || "channel"}:${index}`,
    channel: testChannel,
    model: modelOptions[0] || "",
    modelOptions,
    status: "pending",
    result: createEmptyTestResult()
  };
}

/** 重新测试前重置每一行；缺少模型映射的行直接标为失败。 */
export function resetBulkTestRows(rows: ChannelBulkTestRow[]): void {
  for (const row of rows) {
    row.result = createEmptyTestResult();
    if (!row.model && row.modelOptions?.length) {
      row.model = row.modelOptions[0];
    }
    if (!row.model) {
      row.status = "error";
      row.result.phase = "error";
      row.result.error = "缺少模型映射";
      row.result.body = { error: "缺少模型映射" };
      row.result.duration_ms = 0;
      continue;
    }

    row.status = "pending";
  }
}

/** 取消后把未完成的行（等待中/测试中）标记为已取消。 */
export function markUnfinishedBulkRowsCancelled(rows: ChannelBulkTestRow[]): void {
  for (const row of rows) {
    if (row.status !== "pending" && row.status !== "running") {
      continue;
    }

    row.status = "cancelled";
    row.result.phase = "error";
    row.result.error = "已取消";
    row.result.duration_ms = 0;
  }
}

/** 汇总批量诊断状态。 */
export function summarizeBulkTestRows(rows: ChannelBulkTestRow[]): BulkTestSummary {
  const summary: BulkTestSummary = {
    total: rows.length,
    pending: 0,
    running: 0,
    success: 0,
    error: 0,
    cancelled: 0
  };

  for (const row of rows) {
    switch (row.status) {
      case "pending":
        summary.pending += 1;
        break;
      case "running":
        summary.running += 1;
        break;
      case "success":
        summary.success += 1;
        break;
      case "error":
        summary.error += 1;
        break;
      case "cancelled":
        summary.cancelled += 1;
        break;
      default:
        break;
    }
  }

  return summary;
}

/** 批量诊断结果文案。 */
export function formatBulkTestResult(row: ChannelBulkTestRow): string {
  switch (row.status) {
    case "pending":
      return "等待测试";
    case "running":
      return formatChannelTestResult(row.result) as string;
    case "cancelled":
      return "已取消";
    default:
      return formatChannelTestResult(row.result) as string;
  }
}

/** 批量诊断状态文案。 */
export function formatBulkTestStatus(status: ChannelBulkTestStatus | string): string {
  switch (status) {
    case "pending":
      return "等待";
    case "running":
      return "测试中";
    case "success":
      return "成功";
    case "error":
      return "失败";
    case "cancelled":
      return "取消";
    default:
      return status || "-";
  }
}

/** 批量诊断状态标签类型。 */
export function bulkTestStatusTagType(
  status: ChannelBulkTestStatus | string
): "success" | "danger" | "warning" | "info" {
  switch (status) {
    case "success":
      return "success";
    case "error":
      return "danger";
    case "running":
      return "warning";
    default:
      return "info";
  }
}

/** 是否展示测试详情折叠区。 */
export function hasChannelTestDetails(
  result: ChannelTestResult | null | undefined
): result is ChannelTestResult {
  return Boolean(result?.details || result?.raw_events?.length);
}

/** 测试摘要详情（用于 JSON 展示）。 */
export function channelTestSummaryDetails(
  result: ChannelTestResult | null | undefined
): Record<string, unknown> {
  const details = result?.details || {};
  return {
    status_code: details.status_code,
    duration_ms: details.duration_ms ?? result?.duration_ms,
    request_model: details.request_model,
    upstream_model: details.upstream_model,
    channel_id: details.channel_id,
    channel_type: details.channel_type,
    error: details.error
  };
}

/** JSON 展示（字符串原样输出）。 */
export function formatChannelTestJson(value: unknown): string {
  if (value === null || value === undefined) {
    return "";
  }

  if (typeof value === "string") {
    return value;
  }

  try {
    return JSON.stringify(value, null, 2) ?? "";
  } catch {
    return String(value);
  }
}

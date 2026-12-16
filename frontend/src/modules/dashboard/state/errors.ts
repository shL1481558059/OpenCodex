import type { RecentErrorItem } from "../types";

/** 归一化近期错误 SSE 事件/接口载荷（后端返回数组）。 */
export function normalizeRecentErrorsPayload(payload: unknown): RecentErrorItem[] {
  const list = Array.isArray(payload) ? payload : [];
  return list.map((item: unknown) => {
    const record = (item ?? {}) as Record<string, unknown>;
    const statusCode = record.status_code;
    return {
      id: String(record.id || ""),
      created_at: Number(record.created_at || 0),
      model: String(record.model || "").trim(),
      upstream_model: String(record.upstream_model || "").trim(),
      channel_id: String(record.channel_id || "").trim(),
      channel_name: String(record.channel_name || "").trim(),
      status_code: statusCode === null || statusCode === undefined ? null : Number(statusCode),
      error: String(record.error || "").trim(),
    };
  });
}

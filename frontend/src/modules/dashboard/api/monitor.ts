import { request } from "@/shared/http/client";
import type { ActiveChannelQueueResponse, RecentErrorItem } from "../types";

/**
 * 仪表盘实时监控领域 API。
 *
 * 页面主链路使用对应 SSE 流（见 `useMonitorStream`），这里保留一次性拉取接口，
 * 用于 SSE 不可用或需要初始快照的场景；`signal` 可取消未完成的请求。
 */

/** 当前正在处理的渠道/模型队列快照。 */
export function getActiveChannels(signal?: AbortSignal): Promise<ActiveChannelQueueResponse> {
  return request<ActiveChannelQueueResponse>("/monitor/active-channels", { signal });
}

/** 最近错误请求快照（后端固定取最近 5 条）。 */
export function getRecentErrors(signal?: AbortSignal): Promise<RecentErrorItem[]> {
  return request<RecentErrorItem[]>("/monitor/recent-errors", { signal });
}

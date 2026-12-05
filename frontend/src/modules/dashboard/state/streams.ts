/**
 * SSE 连接状态到界面文案的统一映射。
 *
 * 两条流（队列/错误）状态机相同，仅文案不同；页面与组件只消费这里的纯函数结果。
 */

export type MonitorStreamStatus = "idle" | "connecting" | "live" | "disconnected";

export interface StreamStatusLabels {
  idle: string;
  connecting: string;
  live: string;
  disconnected: string;
}

/** 请求队列流文案（与旧页面一致）。 */
export const QUEUE_STATUS_LABELS: StreamStatusLabels = {
  idle: "连接中",
  connecting: "连接中",
  live: "实时更新中",
  disconnected: "未连接",
};

/** 错误流文案（与旧页面一致）。 */
export const ERROR_STATUS_LABELS: StreamStatusLabels = {
  idle: "获取中",
  connecting: "获取中",
  live: "实时更新中",
  disconnected: "未连接",
};

export function streamStatusText(status: MonitorStreamStatus, labels: StreamStatusLabels): string {
  return labels[status] ?? labels.disconnected;
}

/** 流已建立（收到过数据或心跳）才算实时。 */
export function isStreamConnected(status: MonitorStreamStatus): boolean {
  return status === "live";
}

/** 首次数据到达前视为加载中（含空闲/连接中）。 */
export function isStreamLoading(status: MonitorStreamStatus): boolean {
  return status === "idle" || status === "connecting";
}

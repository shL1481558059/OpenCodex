import { computed, onScopeDispose, ref, shallowRef, type ComputedRef, type Ref, type ShallowRef } from "vue";
import { createSseStream } from "@/shared/realtime/sseClient.js";
import { normalizeRecentErrorsPayload } from "../state/errors";
import { normalizeQueuePayload, type QueueChannel } from "../state/queue";
import {
  ERROR_STATUS_LABELS,
  QUEUE_STATUS_LABELS,
  isStreamConnected,
  isStreamLoading,
  streamStatusText,
  type MonitorStreamStatus,
  type StreamStatusLabels,
} from "../state/streams";
import type { RecentErrorItem } from "../types";

/**
 * 仪表盘实时流的统一组合式封装。
 *
 * 队列与错误两条 SSE 共用同一套状态机（idle/connecting/live/disconnected）、
 * 启动/停止入口与卸载清理；差异只有 path、事件名与载荷归一化函数。
 * 页面离开（组件作用域销毁）时自动 stop，EventSource 不会泄漏。
 */

export interface UseMonitorStreamOptions<T> {
  path: string;
  event: string;
  parse: (payload: unknown) => T[];
  labels: StreamStatusLabels;
}

export interface UseMonitorStreamResult<T> {
  status: Ref<MonitorStreamStatus>;
  items: ShallowRef<T[]>;
  connected: ComputedRef<boolean>;
  loading: ComputedRef<boolean>;
  statusText: ComputedRef<string>;
  start(): void;
  stop(): void;
}

export function useMonitorStream<T>(options: UseMonitorStreamOptions<T>): UseMonitorStreamResult<T> {
  const status = ref<MonitorStreamStatus>("idle");
  const items = shallowRef<T[]>([]);

  const stream = createSseStream({
    path: options.path,
    events: {
      [options.event]: (payload: unknown) => {
        items.value = options.parse(payload);
      },
    },
    onStatus: (next: MonitorStreamStatus) => {
      status.value = next;
    },
  });

  function start(): void {
    stream.start();
  }

  function stop(): void {
    stream.stop();
  }

  const connected = computed(() => isStreamConnected(status.value));
  const loading = computed(() => isStreamLoading(status.value));
  const statusText = computed(() => streamStatusText(status.value, options.labels));

  onScopeDispose(stop);

  return { status, items, connected, loading, statusText, start, stop };
}

/** 请求队列实时流（渠道 + 模型处理中数量）。 */
export function useQueueStream(): UseMonitorStreamResult<QueueChannel> {
  return useMonitorStream<QueueChannel>({
    path: "/monitor/active-channels/stream",
    event: "queue",
    parse: normalizeQueuePayload,
    labels: QUEUE_STATUS_LABELS,
  });
}

/** 近期错误实时流。 */
export function useRecentErrorsStream(): UseMonitorStreamResult<RecentErrorItem> {
  return useMonitorStream<RecentErrorItem>({
    path: "/monitor/recent-errors/stream",
    event: "errors",
    parse: normalizeRecentErrorsPayload,
    labels: ERROR_STATUS_LABELS,
  });
}

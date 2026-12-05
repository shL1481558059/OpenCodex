import { computed, getCurrentScope, onScopeDispose, ref } from "vue";
import { createCurrentConcurrencyStream, type CurrentConcurrencyStatus } from "../api/logs";

function readConcurrency(payload: unknown): number | null {
  if (!payload || typeof payload !== "object") return null;
  const channels = (payload as { channels?: unknown }).channels;
  if (!Array.isArray(channels)) return null;

  let count = 0;
  for (const channel of channels) {
    if (!channel || typeof channel !== "object") return null;
    const processing = (channel as { processing_count?: unknown }).processing_count;
    if (typeof processing !== "number" || !Number.isSafeInteger(processing) || processing < 0) {
      return null;
    }
    count += processing;
    if (!Number.isSafeInteger(count)) return null;
  }
  return count;
}

/** 并发监控独立于日志刷新开关；未知或断连状态不能冒充零并发。 */
export function useCurrentConcurrency() {
  const count = ref<number | null>(null);
  const status = ref<CurrentConcurrencyStatus>("idle");
  let active = false;
  let disposed = false;

  const stream = createCurrentConcurrencyStream({
    onQueue(payload) {
      if (active) count.value = readConcurrency(payload);
    },
    onStatus(next) {
      if (!active) return;
      status.value = next;
      if (next !== "live") count.value = null;
    },
  });

  const statusLabel = computed(() => {
    if (status.value === "disconnected") return "连接已断开";
    if (status.value === "live") return count.value === null ? "等待更新" : "实时更新";
    return "连接中";
  });

  function start(): void {
    if (active || disposed) return;
    active = true;
    count.value = null;
    status.value = "connecting";
    stream.start();
  }

  function stop(): void {
    if (active) {
      active = false;
      stream.stop();
    }
    count.value = null;
    status.value = "idle";
  }

  if (getCurrentScope()) {
    onScopeDispose(() => {
      disposed = true;
      stop();
    });
  }

  return { count, status, statusLabel, start, stop };
}

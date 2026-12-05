import { computed, ref } from "vue";
import { createSseStream } from "@/shared/realtime/sseClient.js";

/** 实时连接状态机（与 shared/realtime/sseClient 一致）。 */
export type ChannelRuntimeStatus = "idle" | "connecting" | "live" | "disconnected";

/** 可注入的 SSE 流（测试用）。 */
export interface ChannelRuntimeStream {
  start: () => void;
  stop: () => void;
}

export type ChannelRuntimeStreamFactory = (options: {
  path: string;
  events: Record<string, (payload: unknown) => void>;
  onStatus?: (status: string) => void;
}) => ChannelRuntimeStream;

export interface UseChannelRuntimeOptions {
  /** 收到 runtime 事件时把快照交给页面合并。 */
  onPayload: (payload: unknown) => void;
  streamFactory?: ChannelRuntimeStreamFactory;
}

const defaultStreamFactory = createSseStream as unknown as ChannelRuntimeStreamFactory;

/**
 * 渠道运行时 SSE 组合式。
 *
 * P1：列表请求与实时流有严格顺序——先等列表返回再启动 SSE；期间如果页面已卸载
 * 或又发起了新的启动流程，用 active + 代次守卫阻止旧响应把流启动在已关闭的界面上。
 */
export function useChannelRuntime(options: UseChannelRuntimeOptions) {
  const streamFactory = options.streamFactory ?? defaultStreamFactory;
  const status = ref<ChannelRuntimeStatus>("idle");
  const starting = ref(false);
  const connected = computed(() => status.value === "live");
  const connecting = computed(() => status.value === "connecting");
  /** 启动准备（等待列表）或正在连接时为 true，供页面展示连接进行中状态。 */
  const loading = computed(() => starting.value || connecting.value);

  let stream: ChannelRuntimeStream | null = null;
  let active = false;
  let generation = 0;

  function createStream(): ChannelRuntimeStream {
    return streamFactory({
      path: "/channels/runtime/stream",
      events: {
        runtime: (payload) => {
          if (!active) return;
          options.onPayload(payload);
        }
      },
      onStatus: (next) => {
        status.value = next as ChannelRuntimeStatus;
      }
    });
  }

  function start(): void {
    if (!active || stream) return;
    stream = createStream();
    stream.start();
  }

  /**
   * 先等待 ready（通常是首次列表加载），成功/失败后仅在页面仍存活且本次启动
   * 仍是最新一次时才建立 SSE。
   */
  async function startAfter(ready: Promise<unknown>): Promise<void> {
    const myGeneration = ++generation;
    active = true;
    starting.value = true;
    try {
      await ready;
    } catch {
      // 与迁移前一致：列表失败也继续建立实时连接，由列表自身提示错误。
    } finally {
      if (myGeneration === generation) starting.value = false;
    }
    if (!active || myGeneration !== generation) return;
    start();
  }

  /** 关闭实时连接（卸载 / 离开路由）。 */
  function stop(): void {
    active = false;
    generation += 1;
    starting.value = false;
    if (stream) {
      stream.stop();
      stream = null;
    }
    status.value = "idle";
  }

  return { status, connected, connecting, loading, start, startAfter, stop };
}
import { computed, getCurrentScope, onScopeDispose, reactive, ref, type Ref } from "vue";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import {
  applyTestStreamEvent,
  buildChannelTestRequest,
  createBulkTestRow,
  createEmptyTestResult,
  createTestErrorResult,
  finalizeTestResult,
  markUnfinishedBulkRowsCancelled,
  resetBulkTestRows,
  summarizeBulkTestRows,
  type BulkTestSummary,
  type ChannelBulkTestRow,
  type ChannelTestEvent,
  type ChannelTestResult
} from "../state/channelDiagnostics";
import { streamChannelTest } from "../state/channelTestStream.js";
import { normalizeBulkConcurrency, normalizeBulkMaxOutputTokens } from "../state/channelValues";
import type { Channel } from "../api/channels";

/** 诊断流式请求函数（可注入，便于测试取消/代次行为）。 */
export interface ChannelTestStreamOptions {
  signal?: AbortSignal;
}

export type ChannelTestStreamFn = (
  payload: unknown,
  onEvent: (event: ChannelTestEvent) => void,
  options?: ChannelTestStreamOptions
) => Promise<void>;

const defaultStream = streamChannelTest as unknown as ChannelTestStreamFn;

export interface UseChannelDiagnosticsOptions {
  stream?: ChannelTestStreamFn;
  now?: () => number;
}

/**
 * 单项渠道诊断。
 *
 * P1 修复：
 * - 请求携带 AbortSignal（迁移前漏传，关闭弹窗/离开页面无法真正取消上游流）；
 * - 切换测试对象、关闭弹窗、离开页面时 cancel()：取消在途请求并推进代次；
 * - 代次守卫保证「取消失效但响应已到」的旧事件不会写回结果。
 */
export function useChannelDiagnostics(options: UseChannelDiagnosticsOptions = {}) {
  const stream = options.stream ?? defaultStream;
  const now = options.now ?? (() => performance.now());
  const result = ref<ChannelTestResult | null>(null) as Ref<ChannelTestResult | null>;
  const loading = ref(false);
  const scope = createRequestScope();
  const guard = createGenerationGuard();
  let active = true;

  async function run(payload: unknown): Promise<void> {
    const generation = guard.next();
    const signal = scope.begin();
    const isCurrent = () => active && guard.isCurrent(generation);
    const startedAt = now();
    loading.value = true;
    result.value = createEmptyTestResult();
    const state = result.value as ChannelTestResult;
    try {
      await stream(
        payload,
        (event) => {
          if (!isCurrent()) return;
          applyTestStreamEvent(state, event);
        },
        { signal }
      );
      if (!isCurrent()) return;
      finalizeTestResult(state);
      state.duration_ms = Math.round(now() - startedAt);
    } catch (error) {
      if (!isCurrent() || isAbortError(error)) return;
      result.value = createTestErrorResult(
        error instanceof Error ? error.message : String(error),
        { durationMs: Math.round(now() - startedAt) }
      );
    } finally {
      if (guard.isCurrent(generation)) loading.value = false;
    }
  }

  /** 取消在途测试（关闭弹窗 / 切换测试对象 / 离开页面）。 */
  function cancel(): void {
    guard.next();
    scope.abort();
    loading.value = false;
  }

  /** 重置测试结果并取消在途请求（打开新的测试对象时调用）。 */
  function reset(): void {
    cancel();
    result.value = null;
  }

  function dispose(): void {
    active = false;
    cancel();
  }

  if (getCurrentScope()) {
    onScopeDispose(dispose);
  }

  return { result, loading, run, cancel, reset, dispose };
}

export interface BulkTestForm {
  prompt: string;
  max_output_tokens: number;
  concurrency: number;
}

export interface UseChannelBulkDiagnosticsOptions {
  stream?: ChannelTestStreamFn;
  now?: () => number;
}

/**
 * 批量渠道诊断：固定并发 worker + 每行独立 AbortController。
 *
 * 取消时中止所有在途行、把未完成行标记为已取消；runToken 防止上一轮的迟到响应
 * 覆盖新一轮的行状态。
 */
export function useChannelBulkDiagnostics(options: UseChannelBulkDiagnosticsOptions = {}) {
  const stream = options.stream ?? defaultStream;
  const now = options.now ?? (() => performance.now());
  const visible = ref(false);
  const running = ref(false);
  const cancelRequested = ref(false);
  const rows = ref<ChannelBulkTestRow[]>([]);
  const form = reactive<BulkTestForm>({ prompt: "你好", max_output_tokens: 256, concurrency: 3 });
  const controllers = new Set<AbortController>();
  let active = true;
  let runToken = 0;

  const summary = computed<BulkTestSummary>(() => summarizeBulkTestRows(rows.value));
  const runButtonText = computed(() => {
    if (running.value) {
      return "测试中";
    }

    return rows.value.some((row) => row.status !== "pending") ? "重新测试" : "开始测试";
  });

  /** 打开批量测试弹窗并按所选渠道生成测试行。 */
  function open(selectedChannels: Channel[]): void {
    rows.value = selectedChannels.map((channel, index) => createBulkTestRow(channel, index));
    cancelRequested.value = false;
    visible.value = true;
  }

  /** 取消全部在途测试。 */
  function cancel(): void {
    cancelRequested.value = true;
    for (const controller of controllers) {
      controller.abort();
    }
  }

  /** 关闭弹窗：运行中先取消，再隐藏。 */
  function close(): void {
    if (running.value) {
      cancel();
    }
    visible.value = false;
  }

  async function runRow(row: ChannelBulkTestRow, token: number): Promise<void> {
    row.status = "running";
    row.result = createEmptyTestResult();
    const controller = new AbortController();
    controllers.add(controller);
    const startedAt = now();
    const isCurrent = () => active && token === runToken && !cancelRequested.value;
    try {
      if (!row.channel?.id) {
        throw new Error("渠道 id 不存在，请先保存渠道");
      }
      const payload = buildChannelTestRequest(
        row.channel.id,
        row.model,
        form.prompt || "你好",
        normalizeBulkMaxOutputTokens(form.max_output_tokens)
      );
      await stream(
        payload,
        (event) => {
          if (!isCurrent()) return;
          applyTestStreamEvent(row.result, event);
        },
        { signal: controller.signal }
      );
      if (!isCurrent()) return;
      finalizeTestResult(row.result);
      row.result.duration_ms = Math.round(now() - startedAt);
      row.status = row.result.phase === "error" ? "error" : "success";
    } catch (error) {
      if (token !== runToken) return;
      const aborted = isAbortError(error);
      row.status = aborted ? "cancelled" : "error";
      row.result = createTestErrorResult(
        aborted ? "已取消" : error instanceof Error ? error.message : String(error),
        {
          durationMs: Math.round(now() - startedAt),
          rawEvents: row.result?.raw_events,
          hasReceivedEvent: row.result?.hasReceivedEvent === true
        }
      );
    } finally {
      controllers.delete(controller);
    }
  }

  /** 运行批量测试（固定并发 worker）。 */
  async function run(): Promise<void> {
    if (running.value || rows.value.length === 0) {
      return;
    }

    cancelRequested.value = false;
    runToken += 1;
    const token = runToken;
    resetBulkTestRows(rows.value);
    const runnableRows = rows.value.filter((row) => row.status === "pending");
    if (runnableRows.length === 0) {
      return;
    }

    running.value = true;
    let cursor = 0;
    const workerCount = Math.min(normalizeBulkConcurrency(form.concurrency), runnableRows.length);
    const worker = async (): Promise<void> => {
      while (!cancelRequested.value) {
        const row = runnableRows[cursor];
        cursor += 1;
        if (!row) {
          return;
        }
        await runRow(row, token);
      }
    };

    try {
      await Promise.all(Array.from({ length: workerCount }, () => worker()));
    } finally {
      if (cancelRequested.value) {
        markUnfinishedBulkRowsCancelled(rows.value);
      }
      controllers.clear();
      running.value = false;
    }
  }

  function dispose(): void {
    active = false;
    cancel();
    controllers.clear();
  }

  if (getCurrentScope()) {
    onScopeDispose(dispose);
  }

  return {
    visible,
    running,
    cancelRequested,
    rows,
    form,
    summary,
    runButtonText,
    open,
    run,
    cancel,
    close,
    dispose
  };
}

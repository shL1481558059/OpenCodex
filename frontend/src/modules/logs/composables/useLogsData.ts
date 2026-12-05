/**
 * 日志列表与统计的服务端数据加载。
 *
 * 两个请求独立作用域：切换筛选/翻页时取消上一代请求，并用代次守卫丢弃
 * 「已取消但响应已到」的旧结果，保证旧筛选永远不会覆盖新筛选。
 * 只有最新一代成功时才写入数据；失败返回 false 交给调用方回滚已应用筛选。
 */

import { computed, ref, type ComputedRef, type Ref } from "vue";
import { getLogStats, listLogs, type LogEventRecord, type LogStatsSummary } from "../api/logs";
import { buildLogListParams, buildLogStatsParams, type LogFilterState } from "../state/logFilters";
import { createDefaultStatsSummary } from "../state/logFormat";
import { createGenerationGuard, createRequestScope } from "@/shared/utils/async";
import { isAbortError, toErrorMessage } from "@/shared/http/client";

export interface LogsDataOptions {
  /** 失败提示（视图注入 ElMessage.error）。 */
  onError?: (message: string) => void;
}

export interface LogsData {
  logs: Ref<LogEventRecord[]>;
  total: Ref<number>;
  summary: Ref<Required<LogStatsSummary>>;
  currencyRate: Ref<number>;
  logsLoading: Ref<boolean>;
  statsLoading: Ref<boolean>;
  hasLoadedLogs: Ref<boolean>;
  hasLoadedStats: Ref<boolean>;
  refreshLoading: ComputedRef<boolean>;
  initialLogsLoading: ComputedRef<boolean>;
  initialStatsLoading: ComputedRef<boolean>;
  loadLogs: (filters: LogFilterState, page: number, pageSize: number) => Promise<boolean>;
  loadStats: (filters: LogFilterState) => Promise<boolean>;
  /** 同时刷新列表与统计；任一失败返回 false（调用方回滚已应用筛选）。 */
  refresh: (filters: LogFilterState, page: number, pageSize: number) => Promise<boolean>;
  dispose: () => void;
}

export function useLogsData(options: LogsDataOptions = {}): LogsData {
  const logs = ref<LogEventRecord[]>([]);
  const total = ref(0);
  const summary = ref<Required<LogStatsSummary>>(createDefaultStatsSummary());
  const currencyRate = ref(7.25);
  const logsLoading = ref(false);
  const statsLoading = ref(false);
  const hasLoadedLogs = ref(false);
  const hasLoadedStats = ref(false);

  const logsScope = createRequestScope();
  const statsScope = createRequestScope();
  const logsGuard = createGenerationGuard();
  const statsGuard = createGenerationGuard();

  const refreshLoading = computed(() => logsLoading.value || statsLoading.value);
  const initialLogsLoading = computed(() => logsLoading.value && !hasLoadedLogs.value);
  const initialStatsLoading = computed(() => statsLoading.value && !hasLoadedStats.value);

  function report(caught: unknown): void {
    if (isAbortError(caught)) return;
    options.onError?.(toErrorMessage(caught));
  }

  async function loadLogs(filters: LogFilterState, page: number, pageSize: number): Promise<boolean> {
    const generation = logsGuard.next();
    const signal = logsScope.begin();
    logsLoading.value = true;
    try {
      const data = await listLogs(buildLogListParams(filters, page, pageSize), signal);
      if (!logsGuard.isCurrent(generation)) return true;
      logs.value = data?.events ?? [];
      total.value = data?.total ?? 0;
      hasLoadedLogs.value = true;
      return true;
    } catch (caught) {
      if (!logsGuard.isCurrent(generation)) return true;
      report(caught);
      return false;
    } finally {
      if (logsGuard.isCurrent(generation)) logsLoading.value = false;
    }
  }

  async function loadStats(filters: LogFilterState): Promise<boolean> {
    const generation = statsGuard.next();
    const signal = statsScope.begin();
    statsLoading.value = true;
    try {
      const data = await getLogStats(buildLogStatsParams(filters), signal);
      if (!statsGuard.isCurrent(generation)) return true;
      currencyRate.value = data?.currency_rate || 7.25;
      summary.value = { ...createDefaultStatsSummary(), ...(data?.summary || {}) };
      hasLoadedStats.value = true;
      return true;
    } catch (caught) {
      if (!statsGuard.isCurrent(generation)) return true;
      report(caught);
      return false;
    } finally {
      if (statsGuard.isCurrent(generation)) statsLoading.value = false;
    }
  }

  /**
   * 同一代次同时加载列表与统计，并「全部成功才提交」。
   *
   * 旧实现两个请求各自立即写状态：列表成功、统计失败时上层只回滚筛选/URL，
   * 页面会残留新筛选的列表 + 旧筛选的统计。这里先暂存两份响应，任一份失败
   * （或被更新的一代取代）都不写入任何状态，保持上一份完整快照。
   */
  async function refresh(filters: LogFilterState, page: number, pageSize: number): Promise<boolean> {
    const logsGeneration = logsGuard.next();
    const statsGeneration = statsGuard.next();
    const logsSignal = logsScope.begin();
    const statsSignal = statsScope.begin();
    logsLoading.value = true;
    statsLoading.value = true;

    try {
      const [logsOutcome, statsOutcome] = await Promise.allSettled([
        listLogs(buildLogListParams(filters, page, pageSize), logsSignal),
        getLogStats(buildLogStatsParams(filters), statsSignal)
      ]);

      // 被更新的一次 refresh/dispose 取代：旧响应直接丢弃，不写状态、不报错。
      if (!logsGuard.isCurrent(logsGeneration) || !statsGuard.isCurrent(statsGeneration)) return true;

      const failures: unknown[] = [];
      if (logsOutcome.status === "rejected" && !isAbortError(logsOutcome.reason)) {
        failures.push(logsOutcome.reason);
      }
      if (statsOutcome.status === "rejected" && !isAbortError(statsOutcome.reason)) {
        failures.push(statsOutcome.reason);
      }
      if (failures.length > 0) {
        for (const failure of failures) report(failure);
        return false;
      }

      const logsData = (logsOutcome as PromiseFulfilledResult<Awaited<ReturnType<typeof listLogs>>>).value;
      const statsData = (statsOutcome as PromiseFulfilledResult<Awaited<ReturnType<typeof getLogStats>>>).value;

      logs.value = logsData?.events ?? [];
      total.value = logsData?.total ?? 0;
      hasLoadedLogs.value = true;

      currencyRate.value = statsData?.currency_rate || 7.25;
      summary.value = { ...createDefaultStatsSummary(), ...(statsData?.summary || {}) };
      hasLoadedStats.value = true;
      return true;
    } finally {
      if (logsGuard.isCurrent(logsGeneration)) logsLoading.value = false;
      if (statsGuard.isCurrent(statsGeneration)) statsLoading.value = false;
    }
  }

  return {
    logs,
    total,
    summary,
    currencyRate,
    logsLoading,
    statsLoading,
    hasLoadedLogs,
    hasLoadedStats,
    refreshLoading,
    initialLogsLoading,
    initialStatsLoading,
    loadLogs,
    loadStats,
    refresh,
    dispose() {
      logsScope.abort();
      statsScope.abort();
      logsGuard.next();
      statsGuard.next();
    }
  };
}

import { computed, onBeforeUnmount, ref, watch, type ComputedRef, type Ref } from "vue";
import { keepPreviousData, useQuery, useQueryClient } from "@tanstack/vue-query";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { isAbortError, toErrorMessage } from "@/shared/http/client";
import { useSessionStore } from "@/modules/auth/stores/session";
import { getStats } from "../api/stats";
import { toStatsQuery, type DashboardRangeState } from "../state/range";
import { normalizeStatsResponse, type DashboardStats } from "../state/stats";

/**
 * 统计历史查询（TanStack Query）。
 *
 * 设计要点：
 * - 时间范围变化只改变 queryKey，由 Query 负责去重/取消旧请求；
 * - 自动刷新用 `refetchInterval`（单一观察者定时器），不再维护 window.setInterval，
 *   因此不会出现「切换范围后旧定时器仍在跑」或并发重叠请求；
 * - 请求可取消：queryFn 透传 `AbortSignal`，离开页面时取消本模块的全部查询。
 */

export const DASHBOARD_AUTO_REFRESH_OPTIONS: readonly number[] = [5, 10, 30, 60];

export const DASHBOARD_STATS_QUERY_ROOT = ["dashboard", "stats"] as const;

/**
 * 统计查询键必须带账号作用域：否则退出/切换账号后，同一 key 的缓存或
 * 在途响应会把上一账号的统计展示给新账号。
 */
export function dashboardStatsQueryKey(scopeKey: string, params: unknown) {
  return [...DASHBOARD_STATS_QUERY_ROOT, scopeKey, params] as const;
}

export interface UseDashboardStatsResult {
  stats: ComputedRef<DashboardStats>;
  loading: ComputedRef<boolean>;
  initialChartLoading: ComputedRef<boolean>;
  autoRefreshSeconds: Ref<number>;
  autoRefreshLabel: ComputedRef<string>;
  setAutoRefreshSeconds(seconds: unknown): void;
  refresh(): Promise<void>;
}

export function useDashboardStats(rangeState: ComputedRef<DashboardRangeState>) {
  const queryClient = useQueryClient();
  const session = useSessionStore();
  const autoRefreshSeconds = ref(0);
  const params = computed(() => toStatsQuery(rangeState.value));
  const query = useQuery({
    queryKey: computed(() => dashboardStatsQueryKey(session.queryScopeKey, params.value)),
    queryFn: ({ signal }) => getStats(params.value, signal),
    refetchInterval: computed(() => (autoRefreshSeconds.value > 0 ? autoRefreshSeconds.value * 1000 : false)),
    // 保留旧实现「页面在后台时也按间隔刷新」的行为。
    refetchIntervalInBackground: true,
    // 仪表盘数据实时性优先：每次进入页面都重新拉取。
    staleTime: 0,
    placeholderData: keepPreviousData,
  });

  const stats = computed<DashboardStats>(() =>
    normalizeStatsResponse(query.data.value, rangeState.value.range),
  );
  const loading = computed(() => query.isFetching.value);
  // 仅首屏（无任何数据）展示骨架 loading；切换范围时保留旧图，避免闪烁。
  const initialChartLoading = computed(() => query.isPending.value);
  const autoRefreshLabel = computed(() =>
    autoRefreshSeconds.value > 0 ? `${autoRefreshSeconds.value} 秒刷新` : "自动刷新",
  );

  function setAutoRefreshSeconds(seconds: unknown): void {
    const next = Number(seconds ?? 0);
    autoRefreshSeconds.value = DASHBOARD_AUTO_REFRESH_OPTIONS.includes(next) ? next : 0;
    // 开启自动刷新时立即执行一次（与旧交互一致）。
    if (autoRefreshSeconds.value > 0) void query.refetch();
  }

  async function refresh(): Promise<void> {
    await query.refetch();
  }

  watch(
    () => query.error.value,
    (error) => {
      if (!error || isAbortError(error)) return;
      ElMessage.error(toErrorMessage(error) || "获取统计数据失败");
    },
  );

  onBeforeUnmount(() => {
    void queryClient.cancelQueries({ queryKey: DASHBOARD_STATS_QUERY_ROOT });
  });

  return {
    stats,
    loading,
    initialChartLoading,
    autoRefreshSeconds,
    autoRefreshLabel,
    setAutoRefreshSeconds,
    refresh,
  };
}

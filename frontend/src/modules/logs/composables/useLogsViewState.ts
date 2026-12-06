/**
 * 日志页可分享视图状态：筛选草稿 vs 已应用筛选、页码/页大小、时间范围 preset、快捷标识字段。
 *
 * 唯一事实来源：URL（route query）。
 * - 用户动作（查询/翻页/清 chip/关联日志）-> 先更新已应用状态 -> 提交 URL -> 通知外部加载；
 * - URL 外部变化（刷新/前进后退/分享链接）-> 解析 URL -> 覆盖已应用与草稿 -> 通知外部加载。
 * 自己提交 URL 引起的 watch 用快照比较忽略，避免重复请求与草稿被清空。
 */

import { computed, reactive, ref, watch, type ComputedRef, type Ref } from "vue";
import {
  LOG_ADVANCED_FILTER_KEYS,
  LOG_FILTER_CHIP_LABELS,
  LOG_FILTER_KEYS,
  applyLogTimePreset,
  buildLogFilterChips,
  cloneLogFilters,
  countAdvancedFilters,
  createDefaultLogFilters,
  isCustomLogTimeRangeValid,
  normalizeLogFilterValue,
  setTextFilterValue,
  type LogFilterState,
  type LogQuickIdentifierField,
  type LogTimePreset
} from "../state/logFilters";
import {
  DEFAULT_LOG_PAGE,
  DEFAULT_LOG_PAGE_SIZE,
  buildLogQuerySnapshot,
  isSameSharedLogQuery,
  parseLogsQuery,
  toLogsQuery,
  type LogQuerySnapshot
} from "../state/logQuery";
import { buildRelatedLogFilters } from "../state/logRelated";

export interface LogsViewStateOptions {
  /** 响应式 route query（由视图传入 computed(() => route.query)）。 */
  routeQuery: Ref<Record<string, unknown>>;
  /** 写回 route query（用户动作 push 一条历史；前进/后退可恢复视图）。 */
  writeQuery: (query: Record<string, string>) => void;
  /** 当前时间来源，便于测试固定时间窗。 */
  now?: () => number;
  /** chip 值格式化（渠道/Key 名称等依赖下拉选项，由视图注入）。 */
  formatChipValue?: (key: string, value: unknown) => string;
  /** 应用或恢复状态后触发列表/统计加载；返回是否成功。 */
  applyFilters?: (snapshot: LogQuerySnapshot) => Promise<boolean>;
}

export interface LogsViewState {
  appliedFilters: LogFilterState;
  draftFilters: LogFilterState;
  page: Ref<number>;
  pageSize: Ref<number>;
  appliedTimePreset: Ref<LogTimePreset>;
  draftTimePreset: Ref<LogTimePreset>;
  appliedIdentifierField: Ref<LogQuickIdentifierField>;
  draftIdentifierField: Ref<LogQuickIdentifierField>;
  identifierValue: Ref<string>;
  filtersDirty: ComputedRef<boolean>;
  activeFilterChips: ComputedRef<{ key: string; label: string }[]>;
  appliedAdvancedFilterCount: ComputedRef<number>;
  draftAdvancedFilterCount: ComputedRef<number>;
  setHandlers: (handlers: Pick<LogsViewStateOptions, "applyFilters" | "formatChipValue">) => void;
  snapshot: () => LogQuerySnapshot;
  /** 用当前已应用状态重新加载（不改变筛选/URL）。 */
  refresh: () => Promise<boolean>;
  /** 草稿自定义时间范围是否合法（视图用于错误提示）。 */
  isDraftTimeRangeValid: () => boolean;
  submit: (page?: number) => Promise<boolean>;
  reset: () => Promise<boolean>;
  clearAdvancedDraft: () => void;
  clearAppliedChip: (key: string) => Promise<boolean>;
  handleTimePresetChange: (preset: LogTimePreset) => void;
  handleIdentifierFieldChange: (field: LogQuickIdentifierField) => void;
  handlePageChange: (page: number) => Promise<boolean>;
  handlePageSizeChange: (size: number) => Promise<boolean>;
  openRelatedLogs: (
    requestId: string,
    requestType: string,
    parentLogId?: string | number | null
  ) => Promise<boolean>;
}

const FALLBACK_FORMAT = (_key: string, value: unknown): string => String(value ?? "");

/**
 * 创建日志页视图状态。
 *
 * 不依赖组件生命周期，可在测试中注入假 route query 验证「刷新/前进后退恢复」。
 */
export function useLogsViewState(options: LogsViewStateOptions): LogsViewState {
  const now = options.now ?? (() => Date.now());
  let formatChipValue = options.formatChipValue ?? FALLBACK_FORMAT;
  let applyFilters = options.applyFilters ?? (async () => true);

  const initial = parseLogsQuery(options.routeQuery.value, now());
  const appliedFilters = reactive<LogFilterState>(cloneLogFilters(initial.filters));
  const draftFilters = reactive<LogFilterState>(cloneLogFilters(initial.filters));
  const page = ref(initial.page);
  const pageSize = ref(initial.pageSize);
  const appliedTimePreset = ref<LogTimePreset>(initial.timePreset);
  const draftTimePreset = ref<LogTimePreset>(initial.timePreset);
  const appliedIdentifierField = ref<LogQuickIdentifierField>(initial.identifierField);
  const draftIdentifierField = ref<LogQuickIdentifierField>(initial.identifierField);
  /** v-model 会先改 draftIdentifierField，这里记住上一字段以清空它的草稿值。 */
  const previousIdentifierField = ref<LogQuickIdentifierField>(initial.identifierField);

  const identifierValue = computed({
    get: () => String(draftFilters[draftIdentifierField.value] || ""),
    set: (value: string) => {
      setTextFilterValue(draftFilters, draftIdentifierField.value, value || "");
    }
  });

  const filtersDirty = computed(
    () =>
      draftTimePreset.value !== appliedTimePreset.value ||
      draftIdentifierField.value !== appliedIdentifierField.value ||
      LOG_FILTER_KEYS.some((key) => {
        // 预设时间的起止值随刷新滑动，只有自定义时间属于用户输入。
        if (draftTimePreset.value !== "custom" && (key === "created_from" || key === "created_to")) {
          return false;
        }
        return normalizeLogFilterValue(key, draftFilters[key]) !== normalizeLogFilterValue(key, appliedFilters[key]);
      })
  );

  const activeFilterChips = computed(() =>
    buildLogFilterChips(appliedFilters, (key, value) => formatChipValue(key, value))
  );
  const appliedAdvancedFilterCount = computed(() =>
    countAdvancedFilters(appliedFilters, appliedIdentifierField.value, appliedTimePreset.value)
  );
  const draftAdvancedFilterCount = computed(() =>
    countAdvancedFilters(draftFilters, draftIdentifierField.value, draftTimePreset.value)
  );

  function snapshot(): LogQuerySnapshot {
    return buildLogQuerySnapshot(
      appliedFilters,
      page.value,
      pageSize.value,
      appliedTimePreset.value,
      appliedIdentifierField.value
    );
  }

  /** 用户动作代次：连续翻页/筛选时只有最后一次动作可以提交或回滚。 */
  let actionToken = 0;
  /** 最后一次成功提交的视图快照；失败回滚必须以它为基线，而不是未成功的中间请求。 */
  let lastCommittedSnapshot: LogQuerySnapshot = snapshot();

  /** 把已应用状态一次性替换为快照（草稿同步重置）。 */
  function applySnapshot(next: LogQuerySnapshot): void {
    Object.assign(appliedFilters, cloneLogFilters(next.filters));
    Object.assign(draftFilters, cloneLogFilters(next.filters));
    page.value = next.page;
    pageSize.value = next.pageSize;
    appliedTimePreset.value = next.timePreset;
    draftTimePreset.value = next.timePreset;
    appliedIdentifierField.value = next.identifierField;
    draftIdentifierField.value = next.identifierField;
    previousIdentifierField.value = next.identifierField;
  }

  /** 只把 URL 同步为当前已应用状态；未变化时不触发导航。 */
  function commitQuery(): void {
    const nextQuery = toLogsQuery(snapshot());
    const current = options.routeQuery.value || {};
    const changed =
      Object.keys(nextQuery).some((key) => String(current[key] ?? "") !== nextQuery[key]) ||
      Object.keys(current).some(
        (key) => !(key in nextQuery) && current[key] !== undefined && String(current[key]) !== ""
      );
    if (changed) options.writeQuery(nextQuery);
  }

  /** 加载失败时回滚到上一份已应用状态（草稿保留，便于用户修改后重试）。 */
  function restoreApplied(previous: LogQuerySnapshot): void {
    Object.assign(appliedFilters, cloneLogFilters(previous.filters));
    page.value = previous.page;
    pageSize.value = previous.pageSize;
    appliedTimePreset.value = previous.timePreset;
    appliedIdentifierField.value = previous.identifierField;
  }

  /**
   * 非自定义 preset 在每次刷新时重新锚定到「当前时间」——这是旧页面的行为
   * （最近 1 小时窗口随刷新滑动）。自定义范围保持用户选择不动。
   */
  function refreshAppliedLogTimeRange(): void {
    if (appliedTimePreset.value === "custom") return;
    const currentTime = now();
    applyLogTimePreset(appliedFilters, appliedTimePreset.value, currentTime);
    if (draftTimePreset.value === appliedTimePreset.value) {
      applyLogTimePreset(draftFilters, draftTimePreset.value, currentTime);
    }
  }

  /**
   * 先加载、后提交 URL：失败时回滚到「最后一次成功提交的快照」。
   *
   * 连续翻页/筛选时旧请求可能被数据层取消并返回 true；它不能提交 URL，
   * 也不能把尚未成功的中间页当作下一次失败回滚的基线。只有最新动作
   * （actionToken 相等）才能提交或回滚。
   */
  async function applyAndCommit(): Promise<boolean> {
    const token = ++actionToken;
    refreshAppliedLogTimeRange();
    const target = snapshot();
    const ok = await applyFilters(target);
    if (token !== actionToken) return true;
    if (!ok) {
      restoreApplied(lastCommittedSnapshot);
      return false;
    }
    commitQuery();
    lastCommittedSnapshot = target;
    return true;
  }

  async function submit(targetPage = 1): Promise<boolean> {
    if (draftTimePreset.value === "custom" && !isCustomLogTimeRangeValid(draftFilters)) {
      return false;
    }
    if (draftTimePreset.value !== "custom") applyLogTimePreset(draftFilters, draftTimePreset.value, now());
    Object.assign(appliedFilters, cloneLogFilters(draftFilters));
    appliedTimePreset.value = draftTimePreset.value;
    appliedIdentifierField.value = draftIdentifierField.value;
    page.value = targetPage;
    return applyAndCommit();
  }

  async function reset(): Promise<boolean> {
    const defaults = createDefaultLogFilters(now());
    Object.assign(draftFilters, cloneLogFilters(defaults));
    draftTimePreset.value = "default";
    draftIdentifierField.value = "request_id";
    return submit(1);
  }

  function clearAdvancedDraft(): void {
    for (const key of LOG_ADVANCED_FILTER_KEYS) {
      if (key !== draftIdentifierField.value) setTextFilterValue(draftFilters, key, "");
    }
    if (draftTimePreset.value === "custom") {
      draftTimePreset.value = "default";
      applyLogTimePreset(draftFilters, "default", now());
    }
  }

  async function clearAppliedChip(key: string): Promise<boolean> {
    const previousDraftValue = draftFilters[key as keyof typeof draftFilters];
    setTextFilterValue(appliedFilters, key, "");
    setTextFilterValue(draftFilters, key, "");
    page.value = 1;
    const ok = await applyAndCommit();
    if (!ok) (draftFilters as unknown as Record<string, unknown>)[key] = previousDraftValue;
    return ok;
  }

  function handleTimePresetChange(preset: LogTimePreset): void {
    if (preset === "custom") return;
    applyLogTimePreset(draftFilters, preset, now());
  }

  function handleIdentifierFieldChange(field: LogQuickIdentifierField): void {
    const previous = previousIdentifierField.value;
    if (previous !== field) setTextFilterValue(draftFilters, previous, "");
    draftIdentifierField.value = field;
    previousIdentifierField.value = field;
  }

  async function handlePageChange(nextPage: number): Promise<boolean> {
    page.value = nextPage;
    return applyAndCommit();
  }

  async function handlePageSizeChange(size: number): Promise<boolean> {
    pageSize.value = size;
    page.value = DEFAULT_LOG_PAGE;
    return applyAndCommit();
  }

  /** 从主请求查看 OCR/渠道尝试子日志，或从子日志回到主请求。 */
  async function openRelatedLogs(
    requestId: string,
    requestType: string,
    parentLogId?: string | number | null
  ): Promise<boolean> {
    const next = buildRelatedLogFilters(appliedFilters, parentLogId, requestId, requestType);
    Object.assign(draftFilters, cloneLogFilters(next.filters));
    draftTimePreset.value = appliedTimePreset.value;
    draftIdentifierField.value = next.identifierField;
    return submit(1);
  }

  // URL 外部变化（刷新/前进后退/分享链接）-> 覆盖已应用状态并重新加载。
  watch(
    () => options.routeQuery.value,
    (query) => {
      const parsed = parseLogsQuery(query, now());
      if (isSameSharedLogQuery(parsed, snapshot())) return;
      // 外部 URL 变化（前进/后退/分享）优先于在途的用户动作。
      const token = ++actionToken;
      applySnapshot(parsed);
      void applyFilters(snapshot()).then((ok) => {
        if (ok && token === actionToken) lastCommittedSnapshot = snapshot();
      });
    },
    { deep: true }
  );

  return {
    appliedFilters,
    draftFilters,
    page,
    pageSize,
    appliedTimePreset,
    draftTimePreset,
    appliedIdentifierField,
    draftIdentifierField,
    identifierValue,
    filtersDirty,
    activeFilterChips,
    appliedAdvancedFilterCount,
    draftAdvancedFilterCount,
    setHandlers(handlers) {
      if (handlers.formatChipValue) formatChipValue = handlers.formatChipValue;
      if (handlers.applyFilters) applyFilters = handlers.applyFilters;
    },
    snapshot,
    refresh: async () => {
      const token = ++actionToken;
      refreshAppliedLogTimeRange();
      commitQuery();
      const ok = await applyFilters(snapshot());
      if (ok && token === actionToken) lastCommittedSnapshot = snapshot();
      return ok;
    },
    isDraftTimeRangeValid: () => isCustomLogTimeRangeValid(draftFilters),
    submit,
    reset,
    clearAdvancedDraft,
    clearAppliedChip,
    handleTimePresetChange,
    handleIdentifierFieldChange,
    handlePageChange,
    handlePageSizeChange,
    openRelatedLogs
  };
}

export { DEFAULT_LOG_PAGE, DEFAULT_LOG_PAGE_SIZE, LOG_FILTER_CHIP_LABELS };

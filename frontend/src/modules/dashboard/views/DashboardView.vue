<template>
  <div class="dashboard">
    <div class="dashboard-toolbar">
      <div>
        <h2>仪表盘</h2>
        <div class="text-muted">实时监控代理服务的消费、Token、延迟与请求趋势</div>
      </div>
      <div class="dashboard-controls">
        <el-segmented v-model="range" :options="rangeOptions" size="small" />
        <el-date-picker
          v-if="range === 'custom' && !isMobile"
          v-model="customRange"
          type="datetimerange"
          size="small"
          start-placeholder="开始时间"
          end-placeholder="结束时间"
          range-separator="至"
          value-format="x"
          :clearable="false"
          @change="handleCustomRangeChange"
        />
        <div v-else-if="range === 'custom'" class="dashboard-custom-range">
          <el-date-picker
            v-model="customRangeStart"
            type="datetime"
            size="small"
            placeholder="开始时间"
            value-format="x"
            :clearable="false"
          />
          <el-date-picker
            v-model="customRangeEnd"
            type="datetime"
            size="small"
            placeholder="结束时间"
            value-format="x"
            :clearable="false"
          />
          <el-button type="primary" size="small" :icon="Check" @click="handleCustomRangeChange">
            应用时间
          </el-button>
        </div>
        <el-button size="small" :icon="Refresh" :loading="statsLoading" @click="handleRefresh">刷新</el-button>
        <el-dropdown trigger="click" @command="setAutoRefreshSeconds">
          <el-button size="small" :type="autoRefreshSeconds ? 'primary' : 'default'" :icon="Refresh">
            {{ autoRefreshLabel }}
          </el-button>
          <template #dropdown>
            <el-dropdown-menu class="log-auto-refresh-menu">
              <div class="log-auto-refresh-menu__title">启用自动刷新</div>
              <el-dropdown-item :command="0">
                <span class="log-auto-refresh-menu__item">
                  <span>关闭</span>
                  <el-icon v-if="autoRefreshSeconds === 0"><Check /></el-icon>
                </span>
              </el-dropdown-item>
              <el-dropdown-item v-for="seconds in autoRefreshOptions" :key="seconds" :command="seconds">
                <span class="log-auto-refresh-menu__item">
                  <span>{{ seconds }} 秒</span>
                  <el-icon v-if="autoRefreshSeconds === seconds"><Check /></el-icon>
                </span>
              </el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
      </div>
    </div>

    <DashboardSummaryCards :cards="summaryCards" />

    <div v-loading="initialChartLoading" class="dashboard-grid">
      <div class="dashboard-top-grid">
        <DashboardChartCard title="请求模型分布" class="dashboard-top-grid__model">
          <div ref="modelChartRef" class="dashboard-card__chart dashboard-card__chart--top" />
        </DashboardChartCard>

        <DashboardQueueCard
          :channels="queueChannels"
          :status-text="queueStatusText"
          :connected="queueConnected"
          :loading="queueLoading"
        />

        <DashboardChartCard title="错误分布" class="dashboard-top-grid__error-dist">
          <div ref="errorDistChartRef" class="dashboard-card__chart dashboard-card__chart--top" />
        </DashboardChartCard>

        <DashboardRecentErrorsCard
          :errors="recentErrors"
          :status-text="errorsStatusText"
          :connected="errorsConnected"
          :loading="errorsLoading"
          @select="openErrorDetail"
        />
      </div>

      <DashboardChartCard title="消费趋势" class="dashboard-cost-card">
        <template #actions>
          <el-segmented v-model="costCurrency" :options="costCurrencyOptions" size="small" />
        </template>
        <div ref="costChartRef" class="dashboard-card__chart" />
      </DashboardChartCard>

      <!-- Token 使用趋势 -->
      <DashboardChartCard title="Token 使用趋势">
        <template #actions>
          <el-segmented v-model="tokenUnit" :options="tokenUnitOptions" size="small" />
        </template>
        <div ref="tokenChartRef" class="dashboard-card__chart" />
      </DashboardChartCard>

      <!-- 首字延迟趋势 -->
      <DashboardChartCard title="首字延迟趋势" unit="ms">
        <div ref="ttftChartRef" class="dashboard-card__chart" />
      </DashboardChartCard>

      <!-- 缓存命中率趋势 -->
      <DashboardChartCard title="缓存命中率趋势" unit="%">
        <div ref="cacheChartRef" class="dashboard-card__chart" />
      </DashboardChartCard>

      <!-- 每分钟请求趋势 -->
      <DashboardChartCard title="每分钟请求趋势" unit="req/min">
        <div ref="rpmChartRef" class="dashboard-card__chart" />
      </DashboardChartCard>
    </div>

    <DashboardErrorDetailDialog
      v-model:visible="errorDetailVisible"
      :loading="errorDetailLoading"
      :error="errorDetailError"
      :detail="errorDetail"
      :is-mobile="isMobile"
      @reset="resetErrorDetail"
    />
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, ref, watch, type Ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { Check, Refresh } from "@element-plus/icons-vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { useThemeStore } from "@/app/stores/theme";
import { useMediaQuery } from "@/shared/composables/useMediaQuery";
import DashboardChartCard from "../components/DashboardChartCard.vue";
import DashboardErrorDetailDialog from "../components/DashboardErrorDetailDialog.vue";
import DashboardQueueCard from "../components/DashboardQueueCard.vue";
import DashboardRecentErrorsCard from "../components/DashboardRecentErrorsCard.vue";
import DashboardSummaryCards from "../components/DashboardSummaryCards.vue";
import { useDashboardCharts, type DashboardChartKey } from "../composables/useDashboardCharts";
import { DASHBOARD_AUTO_REFRESH_OPTIONS, useDashboardStats } from "../composables/useDashboardStats";
import { useErrorDetail } from "../composables/useErrorDetail";
import { useQueueStream, useRecentErrorsStream } from "../composables/useMonitorStream";
import {
  buildCacheChartOption,
  buildCostChartOption,
  buildErrorDistributionChartOption,
  buildModelDistributionChartOption,
  buildRpmChartOption,
  buildTokenChartOption,
  buildTtftChartOption,
} from "../state/chartOptions";
import { buildSummaryCards } from "../state/stats";
import {
  DASHBOARD_RANGE_OPTIONS,
  defaultCustomRange,
  isSameDashboardRange,
  parseDashboardQuery,
  selectDashboardRange,
  stripDashboardQuery,
  toDashboardQuery,
  validateCustomRange,
  type DashboardRangeState,
} from "../state/range";
import type { DashboardRangeKey, RecentErrorItem } from "../types";

// 过渡期保留 props 声明：路由仍会传入 api/active，集成阶段由 lead 统一移除。
// 页面不再读取 props.api / props.active —— HTTP 直接走领域 API，active 恒等于「路由已挂载」。
const route = useRoute();
const router = useRouter();
const themeStore = useThemeStore();
const isDark = computed(() => themeStore.isDark);
const isMobile = useMediaQuery("(max-width: 600px)");

const rangeOptions = DASHBOARD_RANGE_OPTIONS;
const autoRefreshOptions = DASHBOARD_AUTO_REFRESH_OPTIONS;
const costCurrencyOptions = [
  { label: "¥", value: "CNY" },
  { label: "$", value: "USD" },
];
const tokenUnitOptions = [
  { label: "K", value: "K" },
  { label: "M", value: "M" },
];

// --- 时间范围：URL 是唯一事实来源 ---
const initialRange = parseDashboardQuery(route.query);
const rangeState = ref<DashboardRangeState>(initialRange);
const customRange = ref<Array<number | string | null>>([
  initialRange.range === "custom" ? initialRange.customStart : null,
  initialRange.range === "custom" ? initialRange.customEnd : null,
]);

const range = computed<DashboardRangeKey>({
  get: () => rangeState.value.range,
  set: (next) => applyRange(next),
});

const customRangeStart = computed({
  get: () => customRange.value?.[0] ?? null,
  set: (value: number | string | null) => {
    customRange.value = [value, customRange.value?.[1] ?? null];
  },
});
const customRangeEnd = computed({
  get: () => customRange.value?.[1] ?? null,
  set: (value: number | string | null) => {
    customRange.value = [customRange.value?.[0] ?? null, value];
  },
});

const costCurrency = ref<"CNY" | "USD">("CNY");
const tokenUnit = ref<"K" | "M">("K");

function toMillis(value: number | string | null | undefined): number | null {
  if (value === null || value === undefined || value === "") return null;
  const parsed = Number(value);
  return Number.isFinite(parsed) ? parsed : null;
}

/** 把时间范围写回 URL（可分享/刷新恢复），保留其它无关 query。 */
function writeRangeToRoute(next: DashboardRangeState): void {
  const query = { ...stripDashboardQuery(route.query), ...toDashboardQuery(next) };
  void router.replace({ query });
}

function applyRange(next: DashboardRangeKey): void {
  let nextState: DashboardRangeState;
  if (next === "custom") {
    // 与旧交互一致：切回「自定义」时优先复用最近一次选择的时间窗口。
    const start = toMillis(customRange.value?.[0]);
    const end = toMillis(customRange.value?.[1]);
    nextState =
      start !== null && end !== null && start < end
        ? { range: "custom", customStart: start, customEnd: end }
        : selectDashboardRange(rangeState.value, "custom");
    customRange.value = [nextState.customStart, nextState.customEnd];
  } else {
    nextState = selectDashboardRange(rangeState.value, next);
  }
  rangeState.value = nextState;
  writeRangeToRoute(nextState);
}

function handleCustomRangeChange(): void {
  if (rangeState.value.range !== "custom") return;
  const start = toMillis(customRange.value?.[0]);
  const end = toMillis(customRange.value?.[1]);
  const message = validateCustomRange(start, end);
  if (message) {
    ElMessage.warning(message);
    return;
  }
  if (start === null || end === null) return;
  const nextState: DashboardRangeState = { range: "custom", customStart: start, customEnd: end };
  if (isSameDashboardRange(rangeState.value, nextState)) return;
  rangeState.value = nextState;
  writeRangeToRoute(nextState);
}

// 浏览器前进/后退或外部链接变化时恢复范围。
watch(
  () => route.query,
  (query) => {
    const next = parseDashboardQuery(query);
    if (isSameDashboardRange(rangeState.value, next)) return;
    rangeState.value = next;
    if (next.range === "custom") customRange.value = [next.customStart, next.customEnd];
  },
);

// --- 统计查询（TanStack Query，自动刷新用 refetchInterval）---
const {
  stats,
  loading: statsLoading,
  initialChartLoading,
  autoRefreshSeconds,
  autoRefreshLabel,
  setAutoRefreshSeconds,
  refresh,
} = useDashboardStats(computed(() => rangeState.value));

const summaryCards = computed(() => buildSummaryCards(stats.value.summary, stats.value.currencyRate));

async function handleRefresh(): Promise<void> {
  await refresh();
}

// --- 图表 ---
const costChartRef = ref<HTMLElement | null>(null);
const tokenChartRef = ref<HTMLElement | null>(null);
const ttftChartRef = ref<HTMLElement | null>(null);
const cacheChartRef = ref<HTMLElement | null>(null);
const rpmChartRef = ref<HTMLElement | null>(null);
const modelChartRef = ref<HTMLElement | null>(null);
const errorDistChartRef = ref<HTMLElement | null>(null);

const chartContainers = {
  cost: costChartRef,
  token: tokenChartRef,
  ttft: ttftChartRef,
  cache: cacheChartRef,
  rpm: rpmChartRef,
  model: modelChartRef,
  errorDist: errorDistChartRef,
} as Record<DashboardChartKey, Ref<HTMLElement | null>>;

const lineInput = () => ({ points: stats.value.points, range: stats.value.range, isDark: isDark.value });

function chartOptionOf(key: DashboardChartKey) {
  switch (key) {
    case "cost":
      return buildCostChartOption({ ...lineInput(), currency: costCurrency.value });
    case "token":
      return buildTokenChartOption({ ...lineInput(), unit: tokenUnit.value });
    case "ttft":
      return buildTtftChartOption(lineInput());
    case "cache":
      return buildCacheChartOption(lineInput());
    case "rpm":
      return buildRpmChartOption(lineInput());
    case "model":
      return buildModelDistributionChartOption(stats.value.modelDistribution, isDark.value);
    case "errorDist":
    default:
      return buildErrorDistributionChartOption(stats.value.errorDistribution, isDark.value);
  }
}

const { renderAll, renderOne } = useDashboardCharts({
  containers: chartContainers,
  getOption: chartOptionOf,
  isDark,
});

// 数据/展示单位变化时重绘；主题切换由 useDashboardCharts 内部统一处理。
watch(stats, () => renderAll());
watch(costCurrency, () => renderOne("cost"));
watch(tokenUnit, () => renderOne("token"));

// --- 实时流：队列 + 错误（两条流共用封装，卸载自动 stop）---
const {
  items: queueChannels,
  connected: queueConnected,
  loading: queueLoading,
  statusText: queueStatusText,
  start: startQueueStream,
} = useQueueStream();

const {
  items: recentErrors,
  connected: errorsConnected,
  loading: errorsLoading,
  statusText: errorsStatusText,
  start: startErrorsStream,
} = useRecentErrorsStream();

// --- 错误详情 ---
const {
  visible: errorDetailVisible,
  loading: errorDetailLoading,
  error: errorDetailError,
  detail: errorDetail,
  open: openErrorDetailById,
  reset: resetErrorDetail,
} = useErrorDetail();

function openErrorDetail(item: RecentErrorItem): void {
  void openErrorDetailById(item.id);
}

onMounted(() => {
  startQueueStream();
  startErrorsStream();
  // 分享链接只带 range=custom 时补全默认窗口，保证刷新稳定。
  if (rangeState.value.range === "custom" && toDashboardQuery(rangeState.value).start === undefined) {
    const [start, end] = defaultCustomRange();
    customRange.value = [start, end];
    const nextState: DashboardRangeState = { range: "custom", customStart: start, customEnd: end };
    rangeState.value = nextState;
    writeRangeToRoute(nextState);
  }
});

</script>

<style scoped>
.dashboard {
  min-height: 0;
}

.dashboard-toolbar {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 20px;
}

.dashboard-toolbar h2 {
  margin: 0 0 4px;
  line-height: 1.25;
}

.dashboard-controls {
  display: flex;
  align-items: center;
  gap: 12px;
  padding-top: 16px;
  flex-wrap: wrap;
}

.dashboard-custom-range {
  display: flex;
  align-items: center;
  gap: 8px;
}

.dashboard-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
}

.dashboard-top-grid {
  display: grid;
  grid-column: 1 / -1;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr) minmax(0, 1fr) minmax(0, 1fr);
  gap: 16px;
}

.dashboard-top-grid__model,
.dashboard-top-grid__error-dist {
  min-width: 0;
}

.dashboard-cost-card {
  grid-column: 1 / -1;
}

.dashboard-card__chart {
  width: 100%;
  height: 240px;
}

.dashboard-card__chart--top {
  height: 260px;
}

@media (max-width: 900px) {
  .dashboard-toolbar {
    display: block;
  }

  .dashboard-controls {
    justify-content: flex-start;
    padding-top: 16px;
  }

  .dashboard-grid {
    grid-template-columns: minmax(0, 1fr);
  }

  .dashboard-top-grid {
    grid-template-columns: minmax(0, 1fr);
    min-width: 0;
  }
}

@media (max-width: 600px) {
  .dashboard-toolbar {
    margin-bottom: 16px;
  }

  .dashboard-controls {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
    width: 100%;
    padding-top: 12px;
  }

  .dashboard-controls > .el-segmented,
  .dashboard-custom-range {
    grid-column: 1 / -1;
    width: 100%;
  }

  .dashboard-controls > .el-dropdown,
  .dashboard-controls > .el-button,
  .dashboard-controls > .el-dropdown .el-button {
    width: 100%;
  }

  .dashboard-custom-range :deep(.el-date-editor),
  .dashboard-custom-range :deep(.el-input__wrapper) {
    width: 100%;
    min-height: 44px;
  }

  .dashboard-custom-range {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
  }

  .dashboard-controls .el-button {
    min-height: 44px;
  }

  .dashboard-controls :deep(.el-segmented__item) {
    min-width: 0;
    padding-right: 5px;
    padding-left: 5px;
  }
}

@media (min-width: 901px) and (max-width: 1400px) {
  .dashboard-top-grid {
    grid-template-columns: 1fr 1fr;
  }
}
</style>

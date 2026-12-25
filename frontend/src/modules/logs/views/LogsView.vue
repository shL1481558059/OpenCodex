<template>
  <div>
    <div class="toolbar">
      <div>
        <h2>请求日志</h2>
        <div class="text-muted">表格分页展示，详情中查看完整请求与响应</div>
      </div>
      <div class="toolbar-actions">
        <el-popover placement="bottom-end" width="320" trigger="click">
          <template #reference>
            <el-button :icon="Setting">列设置</el-button>
          </template>
          <div class="log-column-settings">
            <div class="log-column-settings__header">
              <span>显示列</span>
              <el-button link type="primary" @click="resetLogColumns">恢复默认</el-button>
            </div>
            <el-checkbox-group v-model="visibleLogColumnKeys" class="log-column-settings__list">
              <div v-for="(column, index) in orderedLogColumns" :key="column.key" class="log-column-settings__item">
                <el-checkbox :label="column.key" :value="column.key">{{ column.label }}</el-checkbox>
                <div class="log-column-settings__actions">
                  <el-button size="small" text :disabled="index === 0" @click="moveLogColumn(index, -1)">上移</el-button>
                  <el-button size="small" text :disabled="index === orderedLogColumns.length - 1" @click="moveLogColumn(index, 1)">下移</el-button>
                </div>
              </div>
            </el-checkbox-group>
          </div>
    </el-popover>
        <el-dropdown trigger="click" @command="setLogSseMode">
          <el-button :type="logSseEnabled ? 'primary' : 'default'" :icon="Lightning">
            {{ logSseLabel }}
          </el-button>
          <template #dropdown>
            <el-dropdown-menu class="log-auto-refresh-menu">
              <div class="log-auto-refresh-menu__title">实时更新</div>
              <el-dropdown-item :command="true">
                <span class="log-auto-refresh-menu__item">
                  <span>开启</span>
                  <el-icon v-if="logSseEnabled"><Check /></el-icon>
                </span>
              </el-dropdown-item>
              <el-dropdown-item :command="false">
                <span class="log-auto-refresh-menu__item">
                  <span>关闭</span>
                  <el-icon v-if="!logSseEnabled"><Check /></el-icon>
                </span>
              </el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
  <el-button :icon="Refresh" :loading="refreshLoading" @click="refreshViewState()">刷新</el-button>
        <el-popconfirm
          v-if="canManageLogs"
          title="确定清除全部请求日志？此操作不可恢复，将删除所有日志、内容引用、SSE 流及 Web Search 续传记录。"
          confirm-button-text="清除"
          cancel-button-text="取消"
          confirm-button-type="danger"
          width="320"
          @confirm="clearAllLogs"
        >
          <template #reference>
            <el-button type="danger" :icon="Delete" :loading="clearingLogs">清除全部日志</el-button>
          </template>
        </el-popconfirm>
      </div>
    </div>

    <LogFilterPanel
      v-model:time-preset="draftLogTimePreset"
      v-model:identifier-field="quickIdentifierField"
      v-model:identifier-value="identifierValue"
      :draft="draftLogFilters"
      :options="filterOptions"
      :option-loading="filterOptionsLoading"
      :loading="refreshLoading"
      :dirty="logFiltersDirty"
      :chips="activeLogFilterChips"
      :applied-advanced-count="appliedAdvancedFilterCount"
      :identifier-suggestions="identifierSuggestions"
      :model-suggestions="modelSuggestions"
      :load-options="loadFilterOptions"
      :filter-visible="handleFilterVisible"
      @submit="submitLogFilters"
      @reset="resetViewState"
      @advanced="advancedFiltersVisible = true"
      @time-change="handleLogTimePresetChange"
      @identifier-change="handleIdentifierFieldChange"
      @clear-chip="clearAppliedChip"
    />

    <LogAdvancedFilterDrawer
      v-model="advancedFiltersVisible"
      :draft="draftLogFilters"
      :options="filterOptions"
      :option-loading="filterOptionsLoading"
      :time-preset="draftLogTimePreset"
      :identifier-field="quickIdentifierField"
      :can-manage="canManageLogs"
      :dirty="logFiltersDirty"
      :loading="refreshLoading"
      :selected-count="draftAdvancedFilterCount"
      :load-options="loadFilterOptions"
      :filter-visible="handleFilterVisible"
      :load-suggestions="loadTextFilterSuggestions"
      @clear="clearAdvancedDraft"
      @apply="applyAdvancedFilters"
    />

    <div class="dashboard-summary-grid log-summary-grid">
      <div
        v-for="card in summaryCards"
        :key="card.key"
        class="dashboard-summary-card"
        :class="`dashboard-summary-card--${card.tone}`"
        :data-card="card.key"
        :aria-busy="card.key !== 'concurrency' && initialStatsLoading"
      >
        <div class="dashboard-summary-card__icon">
          <el-icon><component :is="card.icon" /></el-icon>
        </div>
        <div class="dashboard-summary-card__title" :title="card.title">{{ card.title }}</div>
        <dl v-if="card.metrics" class="log-summary-metrics">
          <div
            v-for="metric in card.metrics"
            :key="metric.key"
            class="log-summary-metric"
            :class="`log-summary-metric--${metric.key}`"
          >
            <dt>{{ metric.label }}</dt>
            <dd>
              <span class="log-summary-metric__value" :title="metric.value">
                {{ initialStatsLoading ? "--" : metric.value }}
              </span>
              <span class="log-summary-metric__unit">{{ metric.unit }}</span>
            </dd>
          </div>
        </dl>
        <template v-else>
          <div class="dashboard-summary-card__value">
            {{ card.key !== "concurrency" && initialStatsLoading ? "--" : card.value }}
          </div>
          <div class="dashboard-summary-card__meta">
            {{ card.key !== "concurrency" && initialStatsLoading ? "加载中" : card.meta }}
          </div>
        </template>
      </div>
    </div>

    <div class="table-area">
      <LogTable
        v-if="!isMobile"
        :logs="logs"
        :columns="visibleLogColumns"
        :loading="initialLogsLoading"
        @detail="openLogDetail"
      />

      <LogMobileList v-else :logs="logs" :loading="initialLogsLoading" @detail="openLogDetail" @copy="copyLogDetailContent" />

      <div class="pagination-bar">
        <el-pagination
          :current-page="logPage"
          :page-size="logPageSize"
          background
          :layout="isMobile ? 'prev, pager, next' : 'total, sizes, prev, pager, next'"
          :pager-count="isMobile ? 5 : 7"
          :size="isMobile ? 'small' : 'default'"
          :page-sizes="[20, 50, 100, 200]"
          :total="logTotal"
          @current-change="handlePageChange"
          @size-change="handleLogPageSizeChange"
        />
      </div>
    </div>

    <LogDetailDialog
      v-model="logDetailVisible"
      :is-mobile="isMobile"
      :loading="logDetailLoading"
      :error="logDetailError"
      :selected-log="selectedLog"
      :active-content-type="logDetail.activeContentType.value"
      :detail-content="logDetail.content.value"
      :content-type="logDetail.contentType.value"
      :content-loading="logDetail.contentLoading.value"
      :content-error="logDetail.contentError.value"
      @closed="logDetail.reset"
      @open-parent="openLogDetailById"
      @related="openRelatedLogs"
      @copy="copyLogDetailContent"
      @section-change="loadLogDetailSection"
      @retry-section="logDetail.retryContent"
    />
  </div>
</template>

<script setup>
import "../styles/logList.css";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { useRoute, useRouter } from "vue-router";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { Box, Check, Coin, Connection, DataLine, Delete, Refresh, Setting, Timer } from "@element-plus/icons-vue";
import LogDetailDialog from "../components/LogDetailDialog.vue";
import LogFilterPanel from "../components/LogFilterPanel.vue";
import LogAdvancedFilterDrawer from "../components/LogAdvancedFilterDrawer.vue";
import LogTable from "../components/LogTable.vue";
import LogMobileList from "../components/LogMobileList.vue";
import { copyText } from "@/shared/utils/clipboard";
import { useMediaQuery } from "@/shared/composables/useMediaQuery";
import { useSessionStore } from "@/modules/auth/stores/session";
import { clearLogs as clearAllRequestLogs } from "../api/logs";
import {
  buildLogSummaryCards,
  formatApiKeyOptionLabel,
  formatChannelOptionLabel,
  formatRequestStatus,
  formatRequestType,
  formatStoredJson,
  readOptionValue,
} from "../state/logFormat";
import { useLogsData } from "../composables/useLogsData";
import { useLogsViewState } from "../composables/useLogsViewState";
import { useLogDetail } from "../composables/useLogDetail";
import { useLogFilterOptions } from "../composables/useLogFilterOptions";
import { useLogsStream } from "../composables/useLogsStream";
import { useCurrentConcurrency } from "../composables/useCurrentConcurrency";
import { useLogColumns } from "../composables/useLogColumns";

// 页面已改为直接 import 领域 API、useSessionStore 取权限，并靠路由挂载/卸载表达可见性。
const route = useRoute();
const router = useRouter();
const session = useSessionStore();
const canManageLogs = computed(() => session.isSuperadmin);
const isMobile = useMediaQuery("(max-width: 600px)");

// --- 可分享视图状态（URL 是已应用筛选的唯一事实来源）---
const routeQuery = computed(() => ({ ...route.query }));
const viewState = useLogsViewState({
  routeQuery,
  writeQuery: (query) => {
    void router.push({ query });
  }
});
const {
  draftFilters: draftLogFilters,
  page: logPage,
  pageSize: logPageSize,
  draftTimePreset: draftLogTimePreset,
  draftIdentifierField: quickIdentifierField,
  identifierValue,
  filtersDirty: logFiltersDirty,
  activeFilterChips: activeLogFilterChips,
  appliedAdvancedFilterCount,
  draftAdvancedFilterCount,
  clearAppliedChip,
  handleTimePresetChange,
  handleIdentifierFieldChange,
  handlePageChange,
  handlePageSizeChange,
  clearAdvancedDraft,
  submit: submitViewState,
  reset: resetViewState,
  refresh: refreshViewState,
  isDraftTimeRangeValid
} = viewState;

// --- 服务端数据：列表 + 统计（可取消 + 代次守卫）---
const logsData = useLogsData({ onError: (message) => ElMessage.error(message) });
const {
  logs,
  total: logTotal,
  summary: logSummary,
  currencyRate: logCurrencyRate,
  refreshLoading,
  initialLogsLoading,
  initialStatsLoading,
  hasLoadedLogs,
  refresh: refreshLogsData
} = logsData;

// --- 筛选下拉与自动补全 ---
const filterOptionsController = useLogFilterOptions({
  getDraftFilters: () => viewState.draftFilters,
  getIdentifierField: () => viewState.draftIdentifierField.value,
  onError: (message) => ElMessage.error(message)
});
const { filterOptions, filterOptionsLoading, loadFilterOptions, loadTextFilterSuggestions, handleFilterVisible } =
  filterOptionsController;

// 已应用 chip 的业务 ID 使用当前选项名称展示，缺失选项仍保留原 ID。
function formatFilterChipValue(key, value) {
  if (key === "request_status") return formatRequestStatus(value);
  if (key === "request_type") return formatRequestType(value);
  if (key === "channel_id") {
    const option = filterOptions.channel_ids.find((item) => readOptionValue(item) === String(value));
    return option ? formatChannelOptionLabel(option) : String(value);
  }
  if (key === "api_key_id") {
    const option = filterOptions.api_key_ids.find((item) => readOptionValue(item) === String(value));
    return option ? formatApiKeyOptionLabel(option) : String(value);
  }
  return String(value);
}

viewState.setHandlers({
  applyFilters: (snapshot) => refreshLogsData(snapshot.filters, snapshot.page, snapshot.pageSize),
  formatChipValue: formatFilterChipValue
});

// --- 详情弹窗 ---
const logDetail = useLogDetail();
const logDetailVisible = logDetail.visible;
const logDetailLoading = logDetail.loading;
const logDetailError = logDetail.error;
const selectedLog = logDetail.selected;

watch(logDetail.error, (message) => {
  if (message) ElMessage.error(message);
});

// --- 列设置 ---
const columns = useLogColumns();
const visibleLogColumnKeys = columns.visibleKeys;
const orderedLogColumns = columns.orderedColumns;
const visibleLogColumns = columns.visibleColumns;
const moveLogColumn = columns.move;
const resetLogColumns = columns.reset;

// --- 统计卡片 ---
const currentConcurrency = useCurrentConcurrency();
const summaryCardIcons = { requests: DataLine, concurrency: Connection, tokens: Box, cost: Coin, throughput: Timer };
const summaryCards = computed(() =>
  buildLogSummaryCards(logSummary.value, logCurrencyRate.value, {
    count: currentConcurrency.count.value,
    status: currentConcurrency.statusLabel.value,
  }).map((card) => ({
    ...card,
    icon: summaryCardIcons[card.key]
  }))
);

// --- 草稿筛选交互 ---
const advancedFiltersVisible = ref(false);

function handleLogTimePresetChange(preset) {
  if (preset === "custom") {
    advancedFiltersVisible.value = true;
    return;
  }
  handleTimePresetChange(preset);
}

async function submitLogFilters(page = 1) {
  if (draftLogTimePreset.value === "custom" && !isDraftTimeRangeValid()) {
    ElMessage.warning("自定义时间范围无效");
    return false;
  }
  return submitViewState(page);
}

async function applyAdvancedFilters() {
  if (await submitLogFilters(1)) advancedFiltersVisible.value = false;
}

// --- 自动补全 ---
function identifierSuggestions(query, callback) {
  return loadTextFilterSuggestions(viewState.draftIdentifierField.value, query, callback, "quick_identifier");
}
function modelSuggestions(query, callback) {
  return loadTextFilterSuggestions("model", query, callback);
}

// --- 分页 / 刷新 ---
async function handleLogPageSizeChange(size) {
  return handlePageSizeChange(Number(size));
}

// --- 实时更新（SSE，卸载自动 stop）---
const logStream = useLogsStream({
  isBusy: () => refreshLoading.value,
  onRefresh: () => {
    void refreshViewState();
  }
});
const logSseEnabled = logStream.enabled;
const logSseLabel = logStream.label;

function setLogSseMode(enabled) {
  logStream.setEnabled(enabled === true);
}

// --- 清除全部日志 ---
const clearingLogs = ref(false);

async function clearAllLogs() {
  clearingLogs.value = true;
  try {
    const result = await clearAllRequestLogs();
    const deleted = result?.deleted_logs ?? 0;
    const continuations = result?.deleted_web_search_continuations ?? 0;
    ElMessage.success("已清除 " + deleted + " 条日志、" + continuations + " 条 Web Search 续传记录");
    await handlePageChange(1);
  } catch (error) {
    ElMessage.error(error.message || "清除日志失败");
  } finally {
    clearingLogs.value = false;
  }
}

// --- 详情打开/关闭/复制 ---
function openLogDetail(row) {
  void logDetail.open(row);
}

function openLogDetailById(logId) {
  void logDetail.openById(logId);
}

function loadLogDetailSection(type) {
  void logDetail.loadContent(type);
}

function openRelatedLogs(requestId, requestType) {
  const parentLogId = logDetail.selected.value?.id;
  logDetail.close();
  void viewState.openRelatedLogs(requestId, requestType, parentLogId);
}

async function copyLogDetailContent(label, value) {
  const text = formatStoredJson(value);
  if (!text) {
    ElMessage.warning(label + "没有可复制内容");
    return;
  }
  const copied = await copyText(text);
  if (copied) ElMessage.success(label + "已复制");
  else ElMessage.error("复制失败");
}

// --- 生命周期：进入路由即加载并启动实时更新；卸载释放请求、SSE、下拉缓存 ---
let disposed = false;

onMounted(async () => {
  currentConcurrency.start();
  if (isMobile.value && viewState.pageSize.value > 20) {
    await handlePageSizeChange(20);
  } else {
    await refreshViewState();
  }
  if (!disposed) logStream.start();
});

watch(isMobile, (mobile) => {
  if (!mobile || disposed) return;
  if (!hasLoadedLogs.value) return;
  if (viewState.pageSize.value <= 20) return;
  void handlePageSizeChange(20);
});

onBeforeUnmount(() => {
  disposed = true;
  logStream.stop();
  logsData.dispose();
  filterOptionsController.dispose();
  logDetail.dispose();
});
</script>

<style scoped>
.log-summary-grid {
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 12px;
  margin: 2px 0 14px;
}

.dashboard-summary-card {
  position: relative;
  min-height: 84px;
  box-sizing: border-box;
  padding: 12px 14px 10px;
  border: 1px solid var(--el-border-color-light);
  border-radius: 8px;
  background: var(--el-bg-color);
  box-shadow: var(--ocx-card-shadow);
  overflow: hidden;
}

.dashboard-summary-card__icon {
  position: absolute;
  top: 12px;
  right: 12px;
  display: grid;
  place-items: center;
  width: 32px;
  height: 32px;
  border-radius: 6px;
  font-size: 16px;
}

.dashboard-summary-card__title {
  padding-right: 36px;
  color: var(--el-text-color-secondary);
  font-size: 12.5px;
  font-weight: 600;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.dashboard-summary-card__value {
  margin-top: 6px;
  color: var(--el-text-color-primary);
  font-size: 17px;
  font-weight: 700;
  line-height: 1.2;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.dashboard-summary-card__meta {
  margin-top: 4px;
  color: var(--el-text-color-secondary);
  font-size: 11px;
  line-height: 1.3;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.log-summary-metrics {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px;
  margin: 6px 0 0;
}

.log-summary-metric {
  min-width: 0;
}

.log-summary-metric dt {
  color: var(--el-text-color-secondary);
  font-size: 11px;
  line-height: 1.3;
}

.log-summary-metric dd {
  margin: 2px 0 0;
}

.log-summary-metric__value {
  display: block;
  overflow: hidden;
  color: var(--el-color-success);
  font-size: 17px;
  font-weight: 700;
  line-height: 1.2;
  white-space: nowrap;
  text-overflow: ellipsis;
}

.log-summary-metric--tpm .log-summary-metric__value {
  color: var(--el-color-danger);
}

.log-summary-metric__unit {
  display: block;
  margin-top: 3px;
  color: var(--el-text-color-secondary);
  font-size: 10.5px;
  line-height: 1.3;
}

.dashboard-summary-card--blue .dashboard-summary-card__icon {
  background: #eef5ff;
  color: #356fc7;
}

html.dark .dashboard-summary-card--blue .dashboard-summary-card__icon {
  background: rgba(56, 189, 248, 0.15);
  color: #38bdf8;
}

.dashboard-summary-card--cyan .dashboard-summary-card__icon {
  background: #eef7fb;
  color: #337ea3;
}

html.dark .dashboard-summary-card--cyan .dashboard-summary-card__icon {
  background: rgba(6, 182, 212, 0.15);
  color: #22d3ee;
}

.dashboard-summary-card--green .dashboard-summary-card__icon {
  background: #edf8f0;
  color: #32865c;
}

html.dark .dashboard-summary-card--green .dashboard-summary-card__icon {
  background: rgba(34, 197, 94, 0.15);
  color: #4ade80;
}

.dashboard-summary-card--red .dashboard-summary-card__icon {
  background: #fdf0f0;
  color: #e05b5b;
}

html.dark .dashboard-summary-card--red .dashboard-summary-card__icon {
  background: rgba(239, 68, 68, 0.15);
  color: #f87171;
}

.dashboard-summary-card--green .dashboard-summary-card__value {
  color: var(--el-color-success);
}

.dashboard-summary-card--red .dashboard-summary-card__value {
  color: var(--el-color-danger);
}

@media (max-width: 1080px) {
  .log-summary-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .log-summary-grid .dashboard-summary-card:last-child:nth-child(odd) {
    grid-column: 1 / -1;
  }
}

@media (max-width: 600px) {
  .log-summary-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }
  .log-summary-grid .dashboard-summary-card {
    padding: 10px 12px 8px;
  }
}

@media (max-width: 600px) {
  .log-summary-grid {
    grid-template-columns: 1fr;
  }

  .pagination-bar {
    display: flex;
    justify-content: center;
    min-width: 0;
    padding-top: 14px;
    overflow: hidden;
  }

  .pagination-bar .el-pagination {
    min-width: 0;
  }

  .log-column-settings__actions .el-button {
    min-height: 44px;
  }

}
</style>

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
  <el-button :icon="Refresh" :loading="refreshLoading" @click="refreshLogPageData()">刷新</el-button>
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

    <div class="log-filter-shell">
      <el-form class="log-filter-form log-filter-quick" @submit.prevent="submitLogFilters(1)">
          <el-form-item label="时间范围" class="log-filter-quick__range">
            <el-select v-model="draftLogTimePreset" @change="handleLogTimePresetChange">
              <el-option
                v-for="item in logTimePresetOptions"
                :key="item.value"
                :label="item.label"
                :value="item.value"
              />
            </el-select>
          </el-form-item>

          <el-form-item label="标识" class="log-filter-quick__identity">
            <div class="log-filter-identity-control">
              <el-select
                v-model="quickIdentifierField"
                class="log-filter-identity-control__type"
                @change="handleIdentifierFieldChange"
              >
                <el-option
                  v-for="item in identifierFieldOptions"
                  :key="item.value"
                  :label="item.label"
                  :value="item.value"
                />
              </el-select>
              <el-autocomplete
                v-model="identifierValue"
                class="log-filter-identity-control__value"
                :fetch-suggestions="identifierSuggestions"
                :debounce="300"
                :trigger-on-focus="false"
                clearable
                placeholder="输入标识值"
                @keyup.enter.stop.prevent="submitLogFilters(1)"
              />
            </div>
          </el-form-item>

          <el-form-item label="状态">
            <el-select v-model="draftLogFilters.request_status" clearable>
              <el-option
                v-for="item in filterOptions.request_statuses"
                :key="item"
                :label="formatRequestStatus(item)"
                :value="item"
              />
            </el-select>
          </el-form-item>

          <el-form-item label="模型">
            <el-autocomplete
              v-model="draftLogFilters.model"
              :fetch-suggestions="modelSuggestions"
              :debounce="300"
              :trigger-on-focus="false"
              clearable
              placeholder="全部模型"
              @keyup.enter.stop.prevent="submitLogFilters(1)"
            />
          </el-form-item>

          <el-form-item label="渠道">
            <el-select
              v-model="draftLogFilters.channel_id"
              clearable
              filterable
              remote
              :remote-method="(query) => loadFilterOptions('channel_id', query)"
              :loading="filterOptionsLoading.channel_id"
              @visible-change="(visible) => handleFilterVisible('channel_id', visible)"
            >
              <el-option
                v-for="item in filterOptions.channel_ids"
                :key="channelOptionValue(item)"
                :label="channelOptionLabel(item)"
                :value="channelOptionValue(item)"
              />
            </el-select>
          </el-form-item>

          <div class="log-filter-quick__actions log-filter-actions">
            <el-button
              type="primary"
              :icon="Search"
              native-type="submit"
              :loading="refreshLoading"
            >
              查询
            </el-button>
            <el-button link @click="resetLogFilters">重置</el-button>
            <el-button
              class="log-filter-advanced-trigger"
              :icon="Filter"
              @click="advancedFiltersVisible = true"
            >
              更多筛选
              <el-tag v-if="appliedAdvancedFilterCount" size="small" effect="plain">
                {{ appliedAdvancedFilterCount }}
              </el-tag>
            </el-button>
          </div>
      </el-form>

      <div
        v-if="activeLogFilterChips.length || logFiltersDirty"
        class="log-active-filters"
        aria-live="polite"
      >
        <span v-if="activeLogFilterChips.length" class="log-active-filters__label">已应用</span>
        <div v-if="activeLogFilterChips.length" class="log-active-filters__list">
          <el-tag
            v-for="chip in activeLogFilterChips"
            :key="chip.key"
            closable
            effect="plain"
            @close="clearAppliedFilterChip(chip.key)"
          >
            {{ chip.label }}
          </el-tag>
        </div>
        <span v-if="logFiltersDirty" class="log-active-filters__pending">
          有未应用更改
        </span>
      </div>
    </div>

    <el-drawer
      v-model="advancedFiltersVisible"
      title="更多筛选"
      direction="rtl"
      size="min(520px, 100vw)"
      class="log-filter-drawer"
    >
      <el-alert
        v-if="logFiltersDirty"
        class="log-filter-drawer__pending"
        title="条件修改后点击“应用筛选”才会刷新列表"
        type="info"
        :closable="false"
      />

      <el-form class="log-filter-advanced-form log-filter-advanced-form--drawer" label-position="top">
        <div v-if="draftLogTimePreset === 'custom'" class="log-filter-section">
          <div class="log-filter-section__title">自定义时间</div>
          <el-form-item label="开始时间">
            <el-date-picker
              v-model="draftLogFilters.created_from"
              type="datetime"
              :clearable="false"
            />
          </el-form-item>
          <el-form-item label="结束时间">
            <el-date-picker
              v-model="draftLogFilters.created_to"
              type="datetime"
              :clearable="false"
            />
          </el-form-item>
        </div>

        <div class="log-filter-section">
          <div class="log-filter-section__title">关联链路</div>
          <el-form-item v-if="quickIdentifierField !== 'request_id'" label="请求 ID">
            <el-autocomplete
              v-model="draftLogFilters.request_id"
              :fetch-suggestions="requestIdSuggestions"
              :debounce="300"
              :trigger-on-focus="false"
              clearable
              @keyup.enter.stop.prevent="applyAdvancedFilters"
            />
          </el-form-item>
          <el-form-item v-if="quickIdentifierField !== 'conversation_key'" label="会话键">
            <el-autocomplete
              v-model="draftLogFilters.conversation_key"
              :fetch-suggestions="conversationKeySuggestions"
              :debounce="300"
              :trigger-on-focus="false"
              clearable
              @keyup.enter.stop.prevent="applyAdvancedFilters"
            />
          </el-form-item>
          <el-form-item v-if="quickIdentifierField !== 'conversation_turn_id'" label="Turn ID">
            <el-autocomplete
              v-model="draftLogFilters.conversation_turn_id"
              :fetch-suggestions="conversationTurnIdSuggestions"
              :debounce="300"
              :trigger-on-focus="false"
              clearable
              @keyup.enter.stop.prevent="applyAdvancedFilters"
            />
          </el-form-item>
          <el-form-item v-if="quickIdentifierField !== 'conversation_window_id'" label="窗口 ID">
            <el-autocomplete
              v-model="draftLogFilters.conversation_window_id"
              :fetch-suggestions="conversationWindowIdSuggestions"
              :debounce="300"
              :trigger-on-focus="false"
              clearable
              @keyup.enter.stop.prevent="applyAdvancedFilters"
            />
          </el-form-item>
          <el-form-item v-if="quickIdentifierField !== 'previous_response_id'" label="上一响应 ID">
            <el-autocomplete
              v-model="draftLogFilters.previous_response_id"
              :fetch-suggestions="previousResponseIdSuggestions"
              :debounce="300"
              :trigger-on-focus="false"
              clearable
              @keyup.enter.stop.prevent="applyAdvancedFilters"
            />
          </el-form-item>
        </div>

        <div class="log-filter-section">
          <div class="log-filter-section__title">请求属性</div>
          <el-form-item label="路径">
            <el-select
              v-model="draftLogFilters.path"
              clearable
              filterable
              remote
              :remote-method="(query) => loadFilterOptions('path', query)"
              :loading="filterOptionsLoading.path"
              @visible-change="(visible) => handleFilterVisible('path', visible)"
            >
              <el-option
                v-for="item in filterOptions.paths"
                :key="item"
                :label="item"
                :value="item"
              />
            </el-select>
          </el-form-item>
          <el-form-item label="日志类型">
            <el-select
              v-model="draftLogFilters.request_type"
              clearable
              @visible-change="(visible) => handleFilterVisible('request_type', visible)"
            >
              <el-option
                v-for="item in filterOptions.request_types"
                :key="item"
                :label="formatRequestType(item)"
                :value="item"
              />
            </el-select>
            <div class="log-filter-help">未选择时默认不含渠道尝试日志</div>
          </el-form-item>
        </div>

        <div class="log-filter-section">
          <div class="log-filter-section__title">结果与权限</div>
          <el-form-item label="状态码">
            <el-select
              v-model="draftLogFilters.status_code"
              clearable
              filterable
              remote
              :remote-method="(query) => loadFilterOptions('status_code', query)"
              :loading="filterOptionsLoading.status_code"
              @visible-change="(visible) => handleFilterVisible('status_code', visible)"
            >
              <el-option
                v-for="item in filterOptions.status_codes"
                :key="item"
                :label="item"
                :value="String(item)"
              />
            </el-select>
          </el-form-item>
          <el-form-item v-if="canManageLogs" label="用户">
            <el-select
              v-model="draftLogFilters.owner_username"
              clearable
              filterable
              remote
              :remote-method="(query) => loadFilterOptions('owner_username', query)"
              :loading="filterOptionsLoading.owner_username"
              @visible-change="(visible) => handleFilterVisible('owner_username', visible)"
            >
              <el-option
                v-for="item in filterOptions.owner_usernames"
                :key="item"
                :label="item"
                :value="item"
              />
            </el-select>
          </el-form-item>
          <el-form-item label="Key 名称">
            <el-select
              v-model="draftLogFilters.api_key_id"
              clearable
              filterable
              remote
              :remote-method="(query) => loadFilterOptions('api_key_id', query)"
              :loading="filterOptionsLoading.api_key_id"
              @visible-change="(visible) => handleFilterVisible('api_key_id', visible)"
            >
              <el-option
                v-for="item in filterOptions.api_key_ids"
                :key="apiKeyOptionValue(item)"
                :label="apiKeyOptionLabel(item)"
                :value="apiKeyOptionValue(item)"
              />
            </el-select>
          </el-form-item>
        </div>
      </el-form>

      <template #footer>
        <div class="log-filter-advanced-actions">
          <span>已选 {{ draftAdvancedFilterCount }} 项</span>
          <el-button @click="clearAdvancedDraft">清空高级</el-button>
          <el-button type="primary" :loading="refreshLoading" @click="applyAdvancedFilters">
            应用筛选
          </el-button>
        </div>
      </template>
    </el-drawer>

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
      <el-table
        v-if="!isMobile"
        class="log-table"
        v-loading="initialLogsLoading"
        :data="logs"
        style="width: 100%"
        empty-text="暂无日志"
      >
        <el-table-column
          v-for="column in visibleLogColumns"
          :key="column.key"
          :prop="column.prop"
          :label="column.label"
          :width="column.width"
          :min-width="column.minWidth"
          :show-overflow-tooltip="column.showOverflowTooltip"
        >
          <template #default="{ row }">
           <el-tag v-if="column.key === 'request_status'" :type="requestStatusTagType(resolveDisplayStatus(row))">
             {{ formatRequestStatus(resolveDisplayStatus(row)) }}
          </el-tag>
            <div v-else-if="column.key === 'created_at'" class="log-cell-stack">
              <div class="log-cell-stack__line">
                <span class="log-cell-stack__label">创建:</span>
                <span class="log-cell-stack__value">{{ formatTimeOrDash(row.created_at) }}</span>
              </div>
              <div class="log-cell-stack__line">
                <span class="log-cell-stack__label">开始:</span>
                <span class="log-cell-stack__value">{{ formatTimeOrDash(row.processing_started_at) }}</span>
              </div>
              <div class="log-cell-stack__line">
                <span class="log-cell-stack__label">完成:</span>
                <span class="log-cell-stack__value">{{ formatTimeOrDash(row.completed_at) }}</span>
              </div>
            </div>
            <div v-else-if="column.key === 'model'" class="log-cell-stack">
              <div class="log-cell-stack__line">
                <span class="log-cell-stack__label">入站:</span>
                <span class="log-cell-stack__value">{{ formatInboundModel(row) || "-" }}</span>
              </div>
              <div class="log-cell-stack__line">
                <span class="log-cell-stack__label">上游:</span>
                <span class="log-cell-stack__value">{{ row.upstream_model || "-" }}</span>
              </div>
              <div class="log-cell-stack__line">
                <span class="log-cell-stack__label">响应:</span>
                <span class="log-cell-stack__value">{{ row.upstream_response_model || "—" }}</span>
              </div>
            </div>
            <div v-else-if="column.key === 'latency'" class="log-cell-stack">
              <div class="log-cell-stack__line">
                <span class="log-cell-stack__label">耗时:</span>
                <span class="log-cell-stack__value">{{ formatLatencyValue(row.duration_ms) }}</span>
              </div>
              <div class="log-cell-stack__line">
                <span class="log-cell-stack__label">TTFT:</span>
                <span class="log-cell-stack__value">{{ formatLatencyValue(row.ttft_ms) }}</span>
              </div>
            </div>
            <div v-else-if="column.key === 'tokens'" class="token-cell">
              <el-tag
                class="token-cell__pill"
                size="small"
                round
                :type="row.is_stream ? 'success' : 'info'"
              >
                {{ row.is_stream ? "流" : "非流" }}
              </el-tag>
              <span>{{ formatTokenSummary(row) }}</span>
            </div>
            <span v-else-if="column.key === 'tps'">{{ formatEndToEndTps(row) }}</span>
            <div v-else-if="column.key === 'cost'" class="token-cell">
              <el-tag
                v-if="pricingPhaseTag(row)"
                class="token-cell__pill"
                size="small"
                round
                :type="pricingPhaseTag(row).type"
              >
                {{ pricingPhaseTag(row).label }}
              </el-tag>
              <span>{{ formatCost(row.cost, row.cost_currency) }}</span>
            </div>
            <span v-else>{{ formatLogCell(row, column) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="90" fixed="right">
          <template #default="{ row }">
            <el-button size="small" :icon="View" @click="openLogDetail(row)">详情</el-button>
          </template>
        </el-table-column>
      </el-table>

      <div v-else v-loading="initialLogsLoading" class="log-mobile-list">
        <el-empty v-if="!initialLogsLoading && logs.length === 0" description="暂无日志" />
        <article
          v-for="row in logs"
          v-else
          :key="row.id || row.request_log_id || `${row.request_id}-${row.created_at}`"
          class="log-mobile-card"
        >
          <header class="log-mobile-card__header">
            <div class="log-mobile-card__tags">
              <el-tag :type="requestStatusTagType(resolveDisplayStatus(row))">
                {{ formatRequestStatus(resolveDisplayStatus(row)) }}
              </el-tag>
              <el-tag effect="plain" :type="requestTypeTagType(row.request_type)">
                {{ formatRequestType(row.request_type) || "未知类型" }}
              </el-tag>
            </div>
            <time>{{ formatTimeOrDash(row.created_at) }}</time>
          </header>

          <div class="log-mobile-card__model">
            <div>
              <strong>{{ formatInboundModel(row) || "-" }}</strong>
              <span v-if="row.upstream_model && row.upstream_model !== formatInboundModel(row)">
                → {{ row.upstream_model }}
              </span>
            </div>
            <div class="log-cell-stack__line">
              <span class="log-cell-stack__label">响应:</span>
              <span class="log-cell-stack__value">{{ row.upstream_response_model || "—" }}</span>
            </div>
          </div>

          <dl class="log-mobile-card__grid">
            <div>
              <dt>用户 / Key</dt>
              <dd>{{ row.owner_username || "-" }} / {{ formatApiKeyName(row) || "-" }}</dd>
            </div>
            <div>
              <dt>渠道</dt>
              <dd>{{ formatChannelName(row) || "-" }}</dd>
            </div>
            <div>
              <dt>状态码</dt>
              <dd>{{ row.status_code ?? "-" }}</dd>
            </div>
            <div>
              <dt>耗时 / TTFT</dt>
              <dd>{{ formatLatencyValue(row.duration_ms) }} / {{ formatLatencyValue(row.ttft_ms) }}</dd>
            </div>
            <div>
              <dt>输出速度</dt>
              <dd>{{ formatEndToEndTps(row) }}</dd>
            </div>
            <div class="log-mobile-card__wide">
              <dt>Token</dt>
              <dd>{{ row.is_stream ? "流式 · " : "" }}{{ formatTokenSummary(row) }}</dd>
            </div>
            <div class="log-mobile-card__wide">
              <dt>成本</dt>
              <dd class="token-cell">
                <el-tag
                  v-if="pricingPhaseTag(row)"
                  class="token-cell__pill"
                  size="small"
                  round
                  :type="pricingPhaseTag(row).type"
                >
                  {{ pricingPhaseTag(row).label }}
                </el-tag>
                <span>{{ formatCost(row.cost, row.cost_currency) }}</span>
              </dd>
            </div>
            <div class="log-mobile-card__wide">
              <dt>请求 ID</dt>
              <dd class="log-mobile-card__request-id">
                <span :title="row.request_id || ''">{{ row.request_id || "-" }}</span>
                <el-tooltip v-if="row.request_id" content="复制请求 ID">
                  <el-button
                    :icon="CopyDocument"
                    circle
                    text
                    aria-label="复制请求 ID"
                    @click="copyLogDetailContent('请求 ID', row.request_id)"
                  />
                </el-tooltip>
              </dd>
            </div>
          </dl>

          <el-button class="log-mobile-card__detail" :icon="View" @click="openLogDetail(row)">
            查看详情
          </el-button>
        </article>
      </div>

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
          @current-change="handleLogPageChange"
          @size-change="handleLogPageSizeChange"
        />
      </div>
    </div>

    <!-- 日志详情 Dialog -->
    <el-dialog
      v-model="logDetailVisible"
      title="日志详情"
      width="900px"
      :fullscreen="isMobile"
      class="log-detail-dialog"
      @closed="resetLogDetail"
    >
      <div v-loading="logDetailLoading">
        <el-alert v-if="logDetailError" :title="logDetailError" type="error" :closable="false" />
        <template v-else-if="selectedLog">
          <el-descriptions :column="isMobile ? 1 : 2" border>
            <el-descriptions-item label="请求 ID">{{ selectedLog.request_id }}</el-descriptions-item>
            <el-descriptions-item label="请求状态">
            <el-tag :type="requestStatusTagType(resolveDisplayStatus(selectedLog))">
               {{ formatRequestStatus(resolveDisplayStatus(selectedLog)) }}
            </el-tag>
            </el-descriptions-item>
            <el-descriptions-item label="请求类型">
              <el-tag :type="requestTypeTagType(selectedLog.request_type)">
                {{ formatRequestType(selectedLog.request_type) }}
              </el-tag>
            </el-descriptions-item>
            <el-descriptions-item label="父日志 ID">
              <template v-if="selectedLog.parent_request_log_id">
                <el-button link type="primary" @click="openLogDetailById(selectedLog.parent_request_log_id)">
                  #{{ selectedLog.parent_request_log_id }}
                </el-button>
              </template>
              <span v-else>-</span>
            </el-descriptions-item>
            <el-descriptions-item label="会话键">{{ selectedLog.conversation_key || "-" }}</el-descriptions-item>
            <el-descriptions-item label="Turn ID">{{ selectedLog.conversation_turn_id || "-" }}</el-descriptions-item>
            <el-descriptions-item label="窗口 ID">{{ selectedLog.conversation_window_id || "-" }}</el-descriptions-item>
            <el-descriptions-item label="上一响应">{{ selectedLog.previous_response_id || "-" }}</el-descriptions-item>
            <el-descriptions-item label="模型">{{ formatInboundModel(selectedLog) }}</el-descriptions-item>
            <el-descriptions-item label="上游模型">{{ selectedLog.upstream_model }}</el-descriptions-item>
            <el-descriptions-item label="上游响应模型">{{ selectedLog.upstream_response_model || "—" }}</el-descriptions-item>
            <el-descriptions-item label="渠道">{{ formatChannelName(selectedLog) || "-" }}</el-descriptions-item>
            <el-descriptions-item label="状态码">{{ selectedLog.status_code }}</el-descriptions-item>
            <el-descriptions-item v-if="selectedLog.request_type === 'main' && (selectedLog.attempt_count || 0) > 0" label="渠道尝试">
              共 {{ selectedLog.attempt_count }} 次
              <span v-if="(selectedLog.failed_attempt_count || 0) > 0" class="log-retry-hint">
                （失败 {{ selectedLog.failed_attempt_count }} 次）
              </span>
            </el-descriptions-item>
            <el-descriptions-item label="成本">{{ formatCost(selectedLog.cost, selectedLog.cost_currency) }}</el-descriptions-item>
            <el-descriptions-item label="计费时段">
              <el-tag
                v-if="pricingPhaseTag(selectedLog)"
                size="small"
                round
                :type="pricingPhaseTag(selectedLog).type"
              >
                {{ pricingPhaseTag(selectedLog).label }}
              </el-tag>
              <span v-else>—</span>
            </el-descriptions-item>
            <el-descriptions-item label="创建时间">{{ formatTimeOrDash(selectedLog.created_at) }}</el-descriptions-item>
            <el-descriptions-item label="开始处理">{{ formatTimeOrDash(selectedLog.processing_started_at) }}</el-descriptions-item>
            <el-descriptions-item label="完成时间">{{ formatTimeOrDash(selectedLog.completed_at) }}</el-descriptions-item>
            <el-descriptions-item label="耗时">{{ formatLatencyValue(selectedLog.duration_ms) }}</el-descriptions-item>
            <el-descriptions-item label="TTFT">{{ formatLatencyValue(selectedLog.ttft_ms) }}</el-descriptions-item>
            <el-descriptions-item label="Token 用量">{{ formatTokenSummary(selectedLog) }}</el-descriptions-item>
            <el-descriptions-item label="输出速度（端到端）">{{ formatEndToEndTps(selectedLog) }}</el-descriptions-item>
            <el-descriptions-item label="生成速度（扣除 TTFT）">{{ formatDecodeTps(selectedLog) }}</el-descriptions-item>
            <el-descriptions-item label="流式写出">
              {{ selectedLog.is_stream ? "是" : "否" }}
            </el-descriptions-item>
          </el-descriptions>
          <div class="log-detail-actions">
            <el-button
              v-if="selectedLog.request_type === 'main' && selectedLog.request_id"
              size="small"
              type="primary"
             plain
             @click="openRelatedLogs(selectedLog.request_id, 'ocr')"
             :disabled="!selectedLog.id"
           >
             查看同请求 OCR 子日志
           </el-button>
           <el-button
             v-if="selectedLog.request_type === 'main' && selectedLog.request_id"
             size="small"
             plain
             @click="openRelatedLogs(selectedLog.request_id, 'attempt')"
             :disabled="!selectedLog.id"
           >
             查看渠道尝试记录
           </el-button>
           <el-button
             v-if="(selectedLog.request_type === 'ocr' || selectedLog.request_type === 'attempt') && selectedLog.request_id"
             size="small"
             plain
             @click="openRelatedLogs(selectedLog.request_id, 'main')"
             :disabled="!selectedLog.id"
           >
             查看主请求日志
           </el-button>
          </div>
          <el-alert v-if="selectedLog?.error" class="log-detail-error" title="错误" type="error" :closable="false">
            <pre class="json-view">{{ selectedLog.error }}</pre>
          </el-alert>
          <el-tabs style="margin-top: 16px">
            <el-tab-pane v-for="section in logDetailSections" :key="section.key" :label="section.label">
              <div class="json-view-frame">
                <el-tooltip :content="`复制${section.label}`">
                  <el-button class="json-copy-button" :icon="CopyDocument" circle size="small" @click="copyLogDetailContent(section.label, selectedLog?.[section.key])" />
                </el-tooltip>
                <div class="json-view json-view--with-action json-view--pretty">
                  <VueJsonPretty :data="parseStoredJson(selectedLog?.[section.key])" :deep="1" show-icon show-length />
                </div>
              </div>
            </el-tab-pane>
          </el-tabs>
        </template>
      </div>
    </el-dialog>
  </div>
</template>

<script setup>
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { useRoute, useRouter } from "vue-router";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { Box, Check, Coin, Connection, CopyDocument, DataLine, Delete, Filter, Refresh, Search, Setting, Timer, View } from "@element-plus/icons-vue";
import VueJsonPretty from "vue-json-pretty";
import "vue-json-pretty/lib/styles.css";
import { copyText } from "@/shared/utils/clipboard";
import { useMediaQuery } from "@/shared/composables/useMediaQuery";
import { useSessionStore } from "@/modules/auth/stores/session";
import { clearLogs as clearAllRequestLogs } from "../api/logs";
import { formatDecodeTps, formatEndToEndTps } from "../state/logTps.js";
import { LOG_IDENTIFIER_FIELD_OPTIONS, LOG_TIME_PRESET_OPTIONS } from "../state/logFilters";
import {
  buildLogSummaryCards,
  formatApiKeyName,
  formatApiKeyOptionLabel,
  formatChannelName,
  formatChannelOptionLabel,
  formatCost,
  formatInboundModel,
  formatLatencyValue,
  formatLogCell,
  formatRequestStatus,
  formatRequestType,
  formatStoredJson,
  formatTimeOrDash,
  formatTokenSummary,
  parseStoredJson,
  pricingPhaseTag,
  readOptionValue,
  requestStatusTagType,
  requestTypeTagType,
  resolveDisplayStatus
} from "../state/logFormat";
import { useLogsData } from "../composables/useLogsData";
import { useLogsViewState } from "../composables/useLogsViewState";
import { useLogDetail } from "../composables/useLogDetail";
import { useLogFilterOptions } from "../composables/useLogFilterOptions";
import { useLogsStream } from "../composables/useLogsStream";
import { useCurrentConcurrency } from "../composables/useCurrentConcurrency";
import { useLogColumns } from "../composables/useLogColumns";

// 过渡期适配器：routes.ts 仍会注入 api/isSuperadmin/active，集成阶段统一移除。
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

function channelOptionValue(item) {
  return readOptionValue(item);
}
function channelOptionLabel(item) {
  return formatChannelOptionLabel(item);
}
function apiKeyOptionValue(item) {
  return readOptionValue(item);
}
function apiKeyOptionLabel(item) {
  return formatApiKeyOptionLabel(item);
}

function formatFilterChipValue(key, value) {
  if (key === "request_status") return formatRequestStatus(value);
  if (key === "request_type") return formatRequestType(value);
  if (key === "channel_id") {
    const option = filterOptions.channel_ids.find((item) => channelOptionValue(item) === String(value));
    return option ? channelOptionLabel(option) : String(value);
  }
  if (key === "api_key_id") {
    const option = filterOptions.api_key_ids.find((item) => apiKeyOptionValue(item) === String(value));
    return option ? apiKeyOptionLabel(option) : String(value);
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
const logDetailSections = [
  { key: "request_headers", label: "请求头" },
  { key: "request_body", label: "原始请求" },
  { key: "upstream_request_body", label: "转换后请求" },
  { key: "upstream_response_body", label: "转换前响应" },
  { key: "response_body", label: "转换后响应" },
  { key: "ocr_json", label: "OCR 元数据" },
  { key: "web_search_json", label: "Web Search" }
];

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

const logTimePresetOptions = LOG_TIME_PRESET_OPTIONS;
const identifierFieldOptions = LOG_IDENTIFIER_FIELD_OPTIONS;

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

function resetLogFilters() {
  return resetViewState();
}

async function clearAppliedFilterChip(key) {
  return clearAppliedChip(key);
}

// --- 自动补全 ---
function identifierSuggestions(query, callback) {
  return loadTextFilterSuggestions(viewState.draftIdentifierField.value, query, callback, "quick_identifier");
}
function requestIdSuggestions(query, callback) {
  return loadTextFilterSuggestions("request_id", query, callback);
}
function conversationKeySuggestions(query, callback) {
  return loadTextFilterSuggestions("conversation_key", query, callback);
}
function conversationTurnIdSuggestions(query, callback) {
  return loadTextFilterSuggestions("conversation_turn_id", query, callback);
}
function conversationWindowIdSuggestions(query, callback) {
  return loadTextFilterSuggestions("conversation_window_id", query, callback);
}
function previousResponseIdSuggestions(query, callback) {
  return loadTextFilterSuggestions("previous_response_id", query, callback);
}
function modelSuggestions(query, callback) {
  return loadTextFilterSuggestions("model", query, callback);
}

// --- 分页 / 刷新 ---
async function refreshLogPageData() {
  return refreshViewState();
}

async function handleLogPageChange(page) {
  return handlePageChange(page);
}

async function handleLogPageSizeChange(size) {
  return handlePageSizeChange(Number(size));
}

// --- 实时更新（SSE，卸载自动 stop）---
const logStream = useLogsStream({
  isBusy: () => refreshLoading.value,
  onRefresh: () => {
    void refreshLogPageData();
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

function resetLogDetail() {
  logDetail.reset();
}

function closeLogDetail() {
  logDetail.close();
}

function openRelatedLogs(requestId, requestType) {
  const parentLogId = logDetail.selected.value?.id;
  closeLogDetail();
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
    await refreshLogPageData();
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
.log-cell-stack {
  display: flex;
  flex-direction: column;
  gap: 2px;
  line-height: 1.35;
}

.log-cell-stack__line {
  display: flex;
  align-items: center;
  gap: 4px;
  min-width: 0;
}

.log-cell-stack__label {
  color: var(--el-text-color-secondary);
  flex: 0 0 auto;
}

.log-cell-stack__value {
  min-width: 0;
  word-break: break-all;
}

.token-cell {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.token-cell__pill {
  flex: 0 0 auto;
}

.log-detail-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-top: 12px;
}

.log-mobile-list {
  display: grid;
  gap: 12px;
}

.log-mobile-card {
  min-width: 0;
  padding: 14px;
  border: 1px solid var(--el-border-color-light);
  border-radius: 8px;
  background: var(--el-bg-color);
}

.log-mobile-card__header,
.log-mobile-card__model {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  min-width: 0;
}

.log-mobile-card__header time {
  color: var(--el-text-color-secondary);
  font-size: 12px;
  text-align: right;
}

.log-mobile-card__tags {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}

.log-mobile-card__model {
  flex-direction: column;
  align-items: flex-start;
  justify-content: flex-start;
  margin-top: 12px;
  padding-bottom: 12px;
  border-bottom: 1px solid var(--el-border-color-lighter);
  overflow-wrap: anywhere;
}

.log-mobile-card__model span {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.log-mobile-card__grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
  margin: 12px 0 0;
}

.log-mobile-card__grid > div {
  min-width: 0;
}

.log-mobile-card__request-id {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.log-mobile-card__request-id > span {
  min-width: 0;
  overflow: hidden;
  font-family: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.log-mobile-card__request-id :deep(.el-button) {
  flex: 0 0 44px;
  width: 44px;
  min-height: 44px;
}

.log-mobile-card__grid dt {
  margin-bottom: 4px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.log-mobile-card__grid dd {
  margin: 0;
  color: var(--el-text-color-primary);
  font-size: 13px;
  line-height: 1.45;
  overflow-wrap: anywhere;
}

.log-mobile-card__wide {
  grid-column: 1 / -1;
}

.log-mobile-card__detail {
  width: 100%;
  min-height: 44px;
  margin-top: 14px;
}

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

  .log-detail-actions {
    align-items: stretch;
    flex-direction: column;
  }

  .log-detail-actions .el-button {
    width: 100%;
    min-height: 44px;
    margin-left: 0;
  }

  :global(.log-detail-dialog .el-dialog__header) {
    padding-right: max(48px, env(safe-area-inset-right));
  }

  :global(.log-detail-dialog .el-dialog__body) {
    padding: 12px;
  }

  :global(.log-detail-dialog .el-descriptions__content),
  :global(.log-detail-dialog .el-tabs__item) {
    overflow-wrap: anywhere;
  }
}
</style>

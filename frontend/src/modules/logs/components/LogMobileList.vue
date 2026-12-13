<template>
  <div v-loading="loading" class="log-mobile-list">
    <el-empty v-if="!loading && logs.length === 0" description="暂无日志" />
    <article v-for="row in logs" v-else :key="row.id || row.request_log_id || `${row.request_id}-${row.created_at}`" class="log-mobile-card">
      <header class="log-mobile-card__header">
        <div class="log-mobile-card__tags">
          <el-tag :type="requestStatusTagType(resolveDisplayStatus(row))">{{ formatRequestStatus(resolveDisplayStatus(row)) }}</el-tag>
          <el-tag effect="plain" :type="requestTypeTagType(row.request_type)">{{ formatRequestType(row.request_type) || "未知类型" }}</el-tag>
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
        <div><dt>用户 / Key</dt><dd>{{ row.owner_username || "-" }} / {{ formatApiKeyName(row) || "-" }}</dd></div>
        <div><dt>渠道</dt><dd>{{ formatChannelName(row) || "-" }}</dd></div>
        <div><dt>状态码</dt><dd>{{ row.status_code ?? "-" }}</dd></div>
        <div><dt>耗时 / TTFT</dt><dd>{{ formatLatencyValue(row.duration_ms) }} / {{ formatLatencyValue(row.ttft_ms) }}</dd></div>
        <div><dt>输出速度</dt><dd>{{ formatEndToEndTps(row) }}</dd></div>
        <div class="log-mobile-card__wide"><dt>Token</dt><dd>{{ row.is_stream ? "流式 · " : "" }}{{ formatTokenSummary(row) }}</dd></div>
        <div class="log-mobile-card__wide">
          <dt>成本</dt>
          <dd class="token-cell">
            <el-tag v-if="pricingPhaseTag(row)" class="token-cell__pill" size="small" round :type="pricingPhaseTag(row)!.type">{{ pricingPhaseTag(row)!.label }}</el-tag>
            <span>{{ formatCost(row.cost, row.cost_currency) }}</span>
          </dd>
        </div>
        <div class="log-mobile-card__wide">
          <dt>请求 ID</dt>
          <dd class="log-mobile-card__request-id">
            <span :title="row.request_id || ''">{{ row.request_id || "-" }}</span>
            <el-tooltip v-if="row.request_id" content="复制请求 ID">
              <el-button :icon="CopyDocument" circle text aria-label="复制请求 ID" @click="emit('copy', '请求 ID', row.request_id)" />
            </el-tooltip>
          </dd>
        </div>
      </dl>
      <el-button class="log-mobile-card__detail" :icon="View" @click="emit('detail', row)">查看详情</el-button>
    </article>
  </div>
</template>

<script setup lang="ts">
import { CopyDocument, View } from "@element-plus/icons-vue";
import type { LogEventRecord } from "../api/logs";
import {
  formatApiKeyName, formatChannelName, formatCost, formatInboundModel, formatLatencyValue,
  formatRequestStatus, formatRequestType, formatTimeOrDash, formatTokenSummary, pricingPhaseTag,
  requestStatusTagType, requestTypeTagType, resolveDisplayStatus,
} from "../state/logFormat";
import { formatEndToEndTps } from "../state/logTps";

type MobileLogRecord = LogEventRecord & { request_log_id?: string | null };
defineProps<{ logs: MobileLogRecord[]; loading: boolean }>();
// 复制与详情仍由原页面处理，不缓存行或自行读取 API。
const emit = defineEmits<{
  detail: [row: LogEventRecord];
  copy: [label: string, value: string | null | undefined];
}>();
</script>

<style scoped>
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
</style>

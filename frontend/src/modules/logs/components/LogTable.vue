<template>
  <el-table class="log-table" v-loading="loading" :data="logs" style="width: 100%" empty-text="暂无日志">
    <el-table-column v-for="column in columns" :key="column.key" :prop="column.prop" :label="column.label"
      :width="column.width" :min-width="column.minWidth" :show-overflow-tooltip="column.showOverflowTooltip">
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
          <el-tag class="token-cell__pill" size="small" round :type="row.is_stream ? 'success' : 'info'">{{ row.is_stream ? "流" : "非流" }}</el-tag>
          <span>{{ formatTokenSummary(row) }}</span>
        </div>
        <span v-else-if="column.key === 'tps'">{{ formatEndToEndTps(row) }}</span>
        <div v-else-if="column.key === 'cost'" class="token-cell">
          <el-tag v-if="pricingPhaseTag(row)" class="token-cell__pill" size="small" round :type="pricingPhaseTag(row)!.type">
            {{ pricingPhaseTag(row)!.label }}
          </el-tag>
          <span>{{ formatCost(row.cost, row.cost_currency) }}</span>
        </div>
        <span v-else>{{ formatLogCell(row, column) }}</span>
      </template>
    </el-table-column>
    <el-table-column label="操作" width="90" fixed="right">
      <template #default="{ row }">
        <el-button size="small" :icon="View" @click="emit('detail', row)">详情</el-button>
      </template>
    </el-table-column>
  </el-table>
</template>

<script setup lang="ts">
import { View } from "@element-plus/icons-vue";
import type { LogEventRecord } from "../api/logs";
import type { LogColumnDefinition } from "../state/logColumns";
import {
  formatCost, formatInboundModel, formatLatencyValue, formatLogCell, formatRequestStatus,
  formatTimeOrDash, formatTokenSummary, pricingPhaseTag, requestStatusTagType, resolveDisplayStatus,
} from "../state/logFormat";
import { formatEndToEndTps } from "../state/logTps";

defineProps<{ logs: LogEventRecord[]; columns: readonly LogColumnDefinition[]; loading: boolean }>();
// 可见列和分页由页面持有，展示只把同一行交给详情入口。
const emit = defineEmits<{ detail: [row: LogEventRecord] }>();
</script>

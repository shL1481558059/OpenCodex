<template>
  <el-dialog
    v-model="visible"
    title="日志详情"
    width="900px"
    :fullscreen="isMobile"
    class="log-detail-dialog"
    @closed="emit('closed')"
  >
    <div v-loading="loading">
      <el-alert v-if="error" :title="error" type="error" :closable="false" />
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
            <el-button v-if="selectedLog.parent_request_log_id" link type="primary" @click="emit('open-parent', selectedLog.parent_request_log_id)">
              #{{ selectedLog.parent_request_log_id }}
            </el-button>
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
            <span v-if="(selectedLog.failed_attempt_count || 0) > 0" class="log-retry-hint">（失败 {{ selectedLog.failed_attempt_count }} 次）</span>
          </el-descriptions-item>
          <el-descriptions-item label="成本">{{ formatCost(selectedLog.cost, selectedLog.cost_currency) }}</el-descriptions-item>
          <el-descriptions-item label="计费时段">
            <el-tag v-if="pricingPhaseTag(selectedLog)" size="small" round :type="pricingPhaseTag(selectedLog)!.type">
              {{ pricingPhaseTag(selectedLog)!.label }}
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
          <el-descriptions-item label="流式写出">{{ selectedLog.is_stream ? "是" : "否" }}</el-descriptions-item>
        </el-descriptions>
        <div class="log-detail-actions">
          <el-button v-if="selectedLog.request_type === 'main' && selectedLog.request_id" size="small" type="primary" plain
            :disabled="!selectedLog.id" @click="emit('related', selectedLog.request_id, 'ocr')">
            查看同请求 OCR 子日志
          </el-button>
          <el-button v-if="selectedLog.request_type === 'main' && selectedLog.request_id" size="small" plain
            :disabled="!selectedLog.id" @click="emit('related', selectedLog.request_id, 'attempt')">
            查看渠道尝试记录
          </el-button>
          <el-button v-if="(selectedLog.request_type === 'ocr' || selectedLog.request_type === 'attempt') && selectedLog.request_id" size="small" plain
            :disabled="!selectedLog.id" @click="emit('related', selectedLog.request_id, 'main')">
            查看主请求日志
          </el-button>
        </div>
        <el-alert v-if="selectedLog.error" class="log-detail-error" title="错误" type="error" :closable="false">
          <pre class="json-view">{{ selectedLog.error }}</pre>
        </el-alert>
        <el-tabs
          :model-value="activeContentType"
          style="margin-top: 16px"
          @tab-change="emit('section-change', $event)"
        >
          <el-tab-pane v-for="section in sections" :key="section.key" :label="section.label" :name="section.key" lazy>
            <div v-if="activeContentType === section.key" class="json-view-frame">
              <el-alert v-if="contentError" :title="contentError" type="error" :closable="false">
                <el-button size="small" @click="emit('retry-section')">重试</el-button>
              </el-alert>
              <div v-else-if="contentLoading" class="json-view-loading">正在加载{{ section.label }}…</div>
              <template v-else-if="contentType === section.key">
                <el-tooltip :content="`复制${section.label}`">
                  <el-button
                    class="json-copy-button"
                    :icon="CopyDocument"
                    circle
                    size="small"
                    @click="emit('copy', section.label, detailContent)"
                  />
                </el-tooltip>
                <div class="json-view json-view--with-action json-view--pretty">
                  <VueJsonPretty :data="parseStoredJson(detailContent) as JSONDataType" :deep="1" show-icon show-length />
                </div>
              </template>
              <div v-else class="json-view-loading">正在加载{{ section.label }}…</div>
            </div>
          </el-tab-pane>
        </el-tabs>
      </template>
    </div>
  </el-dialog>
</template>

<script setup lang="ts">
import { CopyDocument } from "@element-plus/icons-vue";
import VueJsonPretty from "vue-json-pretty";
import type { JSONDataType } from "vue-json-pretty/types/utils";
import "vue-json-pretty/lib/styles.css";
import type { LogDetailContentType, LogDetailRecord } from "../api/logs";
import { formatDecodeTps, formatEndToEndTps } from "../state/logTps";
import {
  formatChannelName, formatCost, formatInboundModel, formatLatencyValue, formatRequestStatus,
  formatRequestType, formatTimeOrDash, formatTokenSummary, parseStoredJson, pricingPhaseTag,
  requestStatusTagType, requestTypeTagType, resolveDisplayStatus,
} from "../state/logFormat";

defineProps<{
  isMobile: boolean;
  loading: boolean;
  error: string;
  selectedLog: LogDetailRecord | null;
  activeContentType: LogDetailContentType;
  detailContent: string | null;
  contentType: LogDetailContentType | null;
  contentLoading: boolean;
  contentError: string;
}>();
const visible = defineModel<boolean>({ required: true });
// 详情请求和关闭后的资源释放仍归页面，展示不持有第二份详情。
const emit = defineEmits<{
  closed: [];
  "open-parent": [id: string];
  related: [requestId: string, requestType: "ocr" | "attempt" | "main"];
  copy: [label: string, value: string | null | undefined];
  "section-change": [type: LogDetailContentType];
  "retry-section": [];
}>();
const sections = [
  { key: "request_headers", label: "请求头" },
  { key: "request_body", label: "原始请求" },
  { key: "upstream_request_body", label: "转换后请求" },
  { key: "upstream_response_body", label: "转换前响应" },
  { key: "response_body", label: "转换后响应" },
  { key: "ocr_json", label: "OCR 元数据" },
  { key: "web_search_json", label: "Web Search" },
] as const;
</script>

<style scoped>
.log-detail-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-top: 12px;
}

.json-view-loading {
  display: grid;
  min-height: 160px;
  place-items: center;
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

@media (max-width: 600px) {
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

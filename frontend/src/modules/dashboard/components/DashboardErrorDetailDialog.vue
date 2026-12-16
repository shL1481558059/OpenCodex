<template>
  <el-dialog
    :model-value="visible"
    title="错误详情"
    width="800px"
    :fullscreen="isMobile"
    class="dashboard-error-dialog"
    @update:model-value="emit('update:visible', $event)"
    @closed="emit('reset')"
  >
    <div v-loading="loading">
      <el-alert v-if="error" :title="error" type="error" :closable="false" />
      <template v-if="detail">
        <el-descriptions :column="isMobile ? 1 : 2" border size="small">
          <el-descriptions-item label="请求ID">{{ detail.request_id || "-" }}</el-descriptions-item>
          <el-descriptions-item label="状态码">{{ detail.status_code || "-" }}</el-descriptions-item>
          <el-descriptions-item label="模型">{{ formatModelName(detail) || "-" }}</el-descriptions-item>
          <el-descriptions-item label="上游模型">{{ detail.upstream_model || "-" }}</el-descriptions-item>
          <el-descriptions-item label="渠道">{{ detail.channel_name || "-" }}</el-descriptions-item>
          <el-descriptions-item label="用户">{{ detail.owner_username || "-" }}</el-descriptions-item>
          <el-descriptions-item label="耗时">{{ detail.duration_ms != null ? `${detail.duration_ms} ms` : "-" }}</el-descriptions-item>
          <el-descriptions-item label="创建时间">{{ formatErrorTime(detail.created_at) }}</el-descriptions-item>
        </el-descriptions>

        <div v-if="detail.error" class="error-detail__section">
          <div class="error-detail__label">错误信息</div>
          <pre class="error-detail__body">{{ detail.error }}</pre>
        </div>

        <div v-if="detail.upstream_response_body" class="error-detail__section">
          <div class="error-detail__label">上游响应体</div>
          <pre class="error-detail__body">{{ detail.upstream_response_body }}</pre>
        </div>

        <div v-if="detail.response_body" class="error-detail__section">
          <div class="error-detail__label">下游响应体</div>
          <pre class="error-detail__body">{{ detail.response_body }}</pre>
        </div>
      </template>
    </div>
  </el-dialog>
</template>

<script setup lang="ts">
import { formatErrorTime, formatModelName } from "../state/format";
import type { LogDetailResponse } from "../types";

/**
 * 错误详情弹窗（纯展示 + 双向 visible）。
 * 请求生命周期由 `useErrorDetail` 管理，组件不直接调 API。
 */
defineProps<{
  visible: boolean;
  loading: boolean;
  error: string;
  detail: LogDetailResponse | null;
  isMobile: boolean;
}>();

const emit = defineEmits<{
  "update:visible": [value: boolean];
  reset: [];
}>();
</script>

<style scoped>
.error-detail__section {
  margin-top: 16px;
}

.error-detail__label {
  margin-bottom: 6px;
  color: var(--el-text-color-secondary);
  font-size: 13px;
  font-weight: 600;
}

.error-detail__body {
  max-height: 320px;
  margin: 0;
  padding: 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  background: var(--el-fill-color-lighter);
  color: var(--el-text-color-primary);
  font-size: 12px;
  line-height: 1.5;
  white-space: pre-wrap;
  word-break: break-all;
  overflow-y: auto;
}

@media (max-width: 600px) {
  :global(.dashboard-error-dialog .el-dialog__body) {
    padding: 12px;
  }

  :global(.dashboard-error-dialog .el-descriptions__content) {
    overflow-wrap: anywhere;
  }
}
</style>

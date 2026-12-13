<template>
  <el-dialog
    v-model="visible"
    title="批量测试渠道"
    width="960px"
    :fullscreen="isMobile"
    class="channel-mobile-dialog bulk-test-dialog"
    :close-on-click-modal="!bulkTestRunning"
    :before-close="beforeClose"
  >
    <el-form label-position="top" :model="form" class="channel-test-form">
      <el-row :gutter="12">
        <el-col :span="12" :xs="24">
          <el-form-item label="提示词">
            <el-input
              :model-value="form.prompt"
            @update:model-value="emit('form-change', { prompt: $event })"
              type="textarea"
              :rows="3"
              placeholder="请输入用于测试连接的提示词"
            />
          </el-form-item>
        </el-col>
        <el-col :span="6" :xs="24">
          <el-form-item label="最大输出 Tokens">
            <el-input-number
              :model-value="form.max_output_tokens"
            @update:model-value="emit('form-change', { max_output_tokens: $event })"
              :min="1"
              :step="1"
              step-strictly
              class="full-width"
            />
          </el-form-item>
        </el-col>
        <el-col :span="6" :xs="24">
          <el-form-item label="并发数">
            <el-input-number
              :model-value="form.concurrency"
            @update:model-value="emit('form-change', { concurrency: $event })"
              :min="1"
              :max="10"
              :step="1"
              step-strictly
              class="full-width"
            />
          </el-form-item>
        </el-col>
      </el-row>
    </el-form>

    <div class="bulk-test-summary">
      <el-tag type="info">总数 {{ bulkTestSummary.total }}</el-tag>
      <el-tag type="success">成功 {{ bulkTestSummary.success }}</el-tag>
      <el-tag type="danger">失败 {{ bulkTestSummary.error }}</el-tag>
      <el-tag type="warning">测试中 {{ bulkTestSummary.running }}</el-tag>
      <el-tag type="info">等待 {{ bulkTestSummary.pending }}</el-tag>
      <el-tag v-if="bulkTestSummary.cancelled" type="info">取消 {{ bulkTestSummary.cancelled }}</el-tag>
    </div>

    <el-table
      v-if="!isMobile"
      :data="bulkTestRows"
      row-key="key"
      max-height="460"
      class="bulk-test-table"
      empty-text="暂无测试渠道"
    >
      <el-table-column prop="channel.name" label="渠道" min-width="150" show-overflow-tooltip>
        <template #default="{ row }">
          {{ row.channel.name || row.channel.id }}
        </template>
      </el-table-column>
      <el-table-column prop="channel.type" label="服务类型" width="110">
        <template #default="{ row }">
          <el-tag>{{ row.channel.type }}</el-tag>
        </template>
      </el-table-column>
      <el-table-column prop="model" label="模型" min-width="170" show-overflow-tooltip>
        <template #default="{ row }">
          <el-select
            :model-value="row.model"
              @update:model-value="emit('row-model-change', row, $event)"
            size="small"
            filterable
            allow-create
            default-first-option
            placeholder="选择模型"
            class="bulk-test-model-select"
          >
            <el-option
              v-for="model in row.modelOptions"
              :key="model"
              :label="model"
              :value="model"
            />
          </el-select>
        </template>
      </el-table-column>
      <el-table-column label="状态" width="100">
        <template #default="{ row }">
          <el-tag :type="bulkTestStatusTagType(row.status)">
            {{ formatBulkTestStatus(row.status) }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column label="耗时" width="100">
        <template #default="{ row }">
          {{ displayMs(row.result?.duration_ms) }}
        </template>
      </el-table-column>
      <el-table-column label="结果" min-width="260">
        <template #default="{ row }">
          <div class="bulk-test-output">{{ formatBulkTestResult(row) }}</div>
        </template>
      </el-table-column>
    </el-table>
    <div v-else class="bulk-test-card-list">
      <div v-if="bulkTestRows.length === 0" class="model-mapping-empty">暂无测试渠道</div>
      <article v-for="row in bulkTestRows" :key="row.key" class="bulk-test-card">
        <div class="bulk-test-card__header">
          <strong>{{ row.channel.name || row.channel.id }}</strong>
          <el-tag size="small" :type="bulkTestStatusTagType(row.status)">
            {{ formatBulkTestStatus(row.status) }}
          </el-tag>
        </div>
        <dl class="bulk-test-card__details">
         <div><dt>服务类型</dt><dd>{{ row.channel.type }}</dd></div>
          <div><dt>模型</dt><dd>
            <el-select
              :model-value="row.model"
              @update:model-value="emit('row-model-change', row, $event)"
              size="small"
              filterable
              allow-create
              default-first-option
              placeholder="选择模型"
              class="bulk-test-model-select"
            >
              <el-option
                v-for="model in row.modelOptions"
                :key="model"
                :label="model"
                :value="model"
              />
            </el-select>
          </dd></div>
         <div><dt>耗时</dt><dd>{{ displayMs(row.result?.duration_ms) }}</dd></div>
        </dl>
        <div class="bulk-test-output">{{ formatBulkTestResult(row) }}</div>
      </article>
    </div>

    <template #footer>
      <div class="drawer-footer">
        <el-button @click="emit('close')">关闭</el-button>
        <el-button v-if="bulkTestRunning" type="warning" @click="emit('cancel')">取消测试</el-button>
        <el-button
          type="primary"
          :loading="bulkTestRunning"
          :disabled="bulkTestRows.length === 0"
          @click="emit('run')"
        >
          {{ bulkTestRunButtonText }}
        </el-button>
      </div>
    </template>
  </el-dialog>
</template>

<script setup lang="ts">
import type { DialogBeforeCloseFn } from "element-plus";
import type { BulkTestForm } from "../composables/useChannelDiagnostics";
import {
  bulkTestStatusTagType,
  formatBulkTestResult,
  formatBulkTestStatus,
  type BulkTestSummary,
  type ChannelBulkTestRow,
} from "../state/channelDiagnostics";
import { displayMs } from "../state/channelValues";

defineProps<{
  isMobile: boolean;
  form: BulkTestForm;
  bulkTestRows: ChannelBulkTestRow[];
  bulkTestRunning: boolean;
  bulkTestSummary: BulkTestSummary;
  bulkTestRunButtonText: string;
  beforeClose: DialogBeforeCloseFn;
}>();
const visible = defineModel<boolean>({ required: true });

// 展示与输入事件不持有 worker；父页按原顺序取消、关闭或启动测试。
const emit = defineEmits<{
  "form-change": [patch: Partial<BulkTestForm>];
  "row-model-change": [row: ChannelBulkTestRow, model: string];
  run: [];
  cancel: [];
  close: [];
}>();
</script>

<style scoped>
.bulk-test-card-list {
  display: grid;
  gap: 10px;
  min-width: 0;
}

.bulk-test-card {
  min-width: 0;
  padding: 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.bulk-test-card__header {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.bulk-test-card__header strong {
  min-width: 0;
  overflow-wrap: anywhere;
}

.bulk-test-card__details {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px 16px;
  margin: 12px 0;
}

.bulk-test-card__details > div {
  min-width: 0;
}

.bulk-test-card__details dt {
  margin-bottom: 3px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.bulk-test-card__details dd {
  min-width: 0;
  margin: 0;
  overflow-wrap: anywhere;
  font-size: 13px;
}

.model-mapping-empty {
  padding: 24px 12px;
  color: var(--el-text-color-secondary);
  text-align: center;
}

.bulk-test-card__header {
  justify-content: space-between;
  align-items: flex-start;
}

.bulk-test-card .bulk-test-output {
  max-height: 180px;
  padding: 10px;
  border-radius: 4px;
  background: var(--el-fill-color-light);
}

@media (max-width: 360px) {

  .bulk-test-card__details {
    grid-template-columns: 1fr;
  }
}
</style>

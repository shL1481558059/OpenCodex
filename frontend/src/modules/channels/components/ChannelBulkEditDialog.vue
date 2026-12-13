<template>
  <el-dialog
    v-model="visible"
    title="批量编辑渠道"
    width="640px"
    :fullscreen="isMobile"
    class="channel-mobile-dialog"
    :before-close="beforeClose"
  >
    <el-alert
      class="bulk-edit-alert"
      type="info"
      :title="`将修改 ${selectedCount} 个渠道`"
      show-icon
      :closable="false"
    />
    <div class="bulk-edit-grid">
      <div class="bulk-edit-row">
        <el-checkbox v-model="bulkEditFields.group_name">分组</el-checkbox>
        <el-input
          v-model="bulkEditDraft.group_name"
          :disabled="!bulkEditFields.group_name"
          placeholder="未分组"
        />
      </div>
      <div class="bulk-edit-row">
        <el-checkbox v-model="bulkEditFields.enabled">启用状态</el-checkbox>
        <el-switch
          v-model="bulkEditDraft.enabled"
          :disabled="!bulkEditFields.enabled"
          inline-prompt
          active-text="启用"
          inactive-text="停用"
          :width="56"
        />
      </div>
      <div class="bulk-edit-row">
        <el-checkbox v-model="bulkEditFields.priority">优先级</el-checkbox>
        <el-input-number
          v-model="bulkEditDraft.priority"
          :disabled="!bulkEditFields.priority"
          :min="0"
          :step="1"
          step-strictly
          class="full-width"
        />
      </div>
      <div class="bulk-edit-row">
        <el-checkbox v-model="bulkEditFields.capacity">容量</el-checkbox>
        <el-input-number
          v-model="bulkEditDraft.capacity"
          :disabled="!bulkEditFields.capacity"
          :min="1"
          :step="1"
          step-strictly
          class="full-width"
        />
      </div>
      <div class="bulk-edit-row">
        <el-checkbox v-model="bulkEditFields.timeout_seconds">超时秒数</el-checkbox>
        <el-input-number
          v-model="bulkEditDraft.timeout_seconds"
          :disabled="!bulkEditFields.timeout_seconds"
          :min="1"
          :step="1"
          step-strictly
          class="full-width"
        />
      </div>
      <div class="bulk-edit-row">
        <el-checkbox v-model="bulkEditFields.retry_count" :disabled="selectedChannelsContainImages">重试次数</el-checkbox>
        <el-input-number
          v-model="bulkEditDraft.retry_count"
          :disabled="selectedChannelsContainImages || !bulkEditFields.retry_count"
          :min="0"
          :step="1"
          step-strictly
          class="full-width"
        />
      </div>
      <div class="bulk-edit-row">
        <el-checkbox v-model="bulkEditFields.circuit_break_duration_seconds">熔断时间</el-checkbox>
        <el-input-number
          v-model="bulkEditDraft.circuit_break_duration_seconds"
          :disabled="!bulkEditFields.circuit_break_duration_seconds"
          :min="0"
          :step="1"
          step-strictly
          class="full-width"
        />
      </div>
    </div>

    <template #footer>
      <div class="drawer-footer">
        <el-button @click="emit('cancel')">取消</el-button>
        <el-button type="primary" :loading="bulkEditSaving" @click="emit('apply')">应用修改</el-button>
      </div>
    </template>
  </el-dialog>
</template>

<script setup lang="ts">
import type { DialogBeforeCloseFn } from "element-plus";
import type { BulkEditDraft, BulkEditFields } from "../state/channelBulkEdit";

defineProps<{
  isMobile: boolean;
  selectedCount: number;
  selectedChannelsContainImages: boolean;
  bulkEditFields: BulkEditFields;
  bulkEditDraft: BulkEditDraft;
  bulkEditSaving: boolean;
  beforeClose: DialogBeforeCloseFn;
}>();
const visible = defineModel<boolean>({ required: true });

// 沿既有表单模式编辑原 fields/draft，提交与确认仍由列表状态/页面负责。
const emit = defineEmits<{ cancel: []; apply: [] }>();
</script>

<style scoped>
.bulk-edit-alert {
  margin-bottom: 14px;
}

.bulk-edit-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px 16px;
}

.bulk-edit-row {
  display: grid;
  grid-template-columns: 112px minmax(0, 1fr);
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.bulk-edit-row :deep(.el-checkbox) {
  margin-right: 0;
  min-width: 0;
}

@media (max-width: 900px) {

  .bulk-edit-grid {
    grid-template-columns: 1fr;
  }
}

@media (max-width: 767px) {

  .bulk-edit-row {
    grid-template-columns: 104px minmax(0, 1fr);
  }
}
</style>

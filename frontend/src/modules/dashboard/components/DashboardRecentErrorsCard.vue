<template>
  <div class="dashboard-card dashboard-top-grid__recent-errors">
    <div class="dashboard-card__header">
      <span>请求错误</span>
      <span class="dashboard-queue__status" :class="{ 'dashboard-queue__status--live': connected }">
        {{ statusText }}
      </span>
    </div>
    <div class="dashboard-errors">
      <div v-if="loading" class="dashboard-queue__empty">正在获取错误日志...</div>
      <div v-else-if="errors.length === 0" class="dashboard-queue__empty">暂无错误请求</div>
      <template v-else>
        <div v-for="item in errors" :key="item.id" class="dashboard-errors__item" @click="emit('select', item)">
          <div class="dashboard-errors__main">
            <span class="dashboard-errors__model">{{ formatModelPair(item) }}</span>
            <span class="dashboard-errors__code" :class="errorStatusCodeClass(item.status_code)">
              {{ item.status_code || "N/A" }}
            </span>
          </div>
          <div class="dashboard-errors__error">{{ item.error || "无错误信息" }}</div>
          <div class="dashboard-errors__meta">{{ formatErrorTime(item.created_at) }}</div>
        </div>
      </template>
    </div>
  </div>
</template>

<script setup lang="ts">
import { errorStatusCodeClass, formatErrorTime, formatModelPair } from "../state/format";
import type { RecentErrorItem } from "../types";

/** 近期错误卡片：点击条目上抛选中事件，由页面打开详情弹窗。 */
defineProps<{
  errors: RecentErrorItem[];
  statusText: string;
  connected: boolean;
  loading: boolean;
}>();

const emit = defineEmits<{
  select: [item: RecentErrorItem];
}>();
</script>

<style scoped>
.dashboard-card {
  padding: 16px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  background: var(--el-bg-color);
}

.dashboard-card__header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;
  font-weight: 600;
  font-size: 14px;
}

.dashboard-top-grid__recent-errors {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.dashboard-queue__status {
  color: var(--el-text-color-secondary);
  font-size: 12px;
  font-weight: 400;
}

.dashboard-queue__status--live {
  color: var(--el-color-success);
}

.dashboard-queue__empty {
  display: flex;
  align-items: center;
  justify-content: center;
  flex: 1;
  min-height: 180px;
  color: var(--el-text-color-secondary);
  font-size: 13px;
  border: 1px dashed var(--el-border-color-light);
  border-radius: 8px;
  background: var(--el-fill-color-lighter);
}

.dashboard-errors {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 8px;
  min-height: 260px;
  padding-top: 4px;
  overflow-y: auto;
}

.dashboard-errors__item {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 8px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  background: var(--el-fill-color-lighter);
  cursor: pointer;
  transition: border-color 0.15s;
}

.dashboard-errors__item:hover {
  border-color: var(--el-color-danger-light-5);
  background: var(--el-fill-color);
}

.dashboard-errors__main {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.dashboard-errors__model {
  flex: 1;
  min-width: 0;
  color: var(--el-text-color-primary);
  font-size: 13px;
  font-weight: 500;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dashboard-errors__code {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 36px;
  padding: 1px 6px;
  border-radius: 4px;
  font-size: 12px;
  font-weight: 700;
  color: #fff;
  background: var(--el-color-info);
}

.dashboard-errors__code--4xx {
  background: #e6a23c;
}

.dashboard-errors__code--5xx {
  background: #f56c6c;
}

.dashboard-errors__error {
  color: var(--el-text-color-secondary);
  font-size: 12px;
  line-height: 1.4;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dashboard-errors__meta {
  color: var(--el-text-color-placeholder);
  font-size: 11px;
}

@media (max-width: 600px) {
  .dashboard-errors__item {
    min-height: 44px;
  }

  .dashboard-errors__model,
  .dashboard-errors__error {
    overflow-wrap: anywhere;
  }
}
</style>

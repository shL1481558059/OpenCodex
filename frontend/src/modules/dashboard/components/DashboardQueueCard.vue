<template>
  <div class="dashboard-card dashboard-top-grid__queue">
    <div class="dashboard-card__header">
      <span>请求队列</span>
      <span class="dashboard-queue__status" :class="{ 'dashboard-queue__status--live': connected }">
        {{ statusText }}
      </span>
    </div>

    <div class="dashboard-queue">
      <div v-if="loading" class="dashboard-queue__empty">正在连接实时队列...</div>
      <div v-else-if="channels.length === 0" class="dashboard-queue__empty">当前没有正在处理的渠道</div>
      <template v-else>
        <QueueChannelItem v-for="item in topItems" :key="item.channel_id" :item="item" />

        <div v-if="overflowItems.length > 0" class="dashboard-queue__more">
          <el-popover placement="bottom-end" :width="320" trigger="click">
            <template #reference>
              <el-button size="small" text class="dashboard-queue__more-button">
                查看更多 +{{ overflowItems.length }}
              </el-button>
            </template>

            <div class="dashboard-queue-popover">
              <QueueChannelItem
                v-for="item in overflowItems"
                :key="`overflow-${item.channel_id}`"
                :item="item"
                popover
              />
            </div>
          </el-popover>
        </div>
      </template>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed } from "vue";
import QueueChannelItem from "./QueueChannelItem.vue";
import { splitQueueChannels, type QueueChannel } from "../state/queue";

/** 请求队列卡片：数据来自 SSE，组件只做首屏/溢出拆分。 */
const props = defineProps<{
  channels: QueueChannel[];
  statusText: string;
  connected: boolean;
  loading: boolean;
}>();

const topItems = computed(() => splitQueueChannels(props.channels).top);
const overflowItems = computed(() => splitQueueChannels(props.channels).overflow);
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

.dashboard-top-grid__queue {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.dashboard-queue {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 10px;
  min-height: 260px;
  padding-top: 4px;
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

.dashboard-queue__more {
  padding-top: 2px;
}

.dashboard-queue__more-button {
  padding-right: 0;
  padding-left: 0;
  font-weight: 500;
}

.dashboard-queue-popover {
  max-height: 280px;
  overflow: auto;
}
</style>

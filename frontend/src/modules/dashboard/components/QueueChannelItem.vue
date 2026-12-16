<template>
  <div class="dashboard-queue__item" :class="{ 'dashboard-queue__item--popover': popover }">
    <div class="dashboard-queue__content">
      <span class="dashboard-queue__name">{{ item.channel_name }}</span>
      <div v-if="item.models.length > 0" class="dashboard-queue__models">
        <div
          v-for="model in visibleQueueModels(item)"
          :key="queueModelKey(model)"
          class="dashboard-queue__model"
        >
          <span class="dashboard-queue__model-name">{{ formatModelPair(model, item) }}</span>
          <span class="dashboard-queue__model-count">{{ model.processing_count }}</span>
        </div>
        <div v-if="queueModelOverflowCount(item) > 0" class="dashboard-queue__model-more">
          <el-popover placement="right" :width="360" trigger="click">
            <template #reference>
              <el-button size="small" text class="dashboard-queue__model-more-button">
                +{{ queueModelOverflowCount(item) }} 个模型
              </el-button>
            </template>
            <div class="dashboard-queue-model-popover">
              <div
                v-for="model in hiddenQueueModels(item)"
                :key="`hidden-${queueModelKey(model)}`"
                class="dashboard-queue__model dashboard-queue__model--popover"
              >
                <span class="dashboard-queue__model-name">{{ formatModelPair(model, item) }}</span>
                <span class="dashboard-queue__model-count">{{ model.processing_count }}</span>
              </div>
            </div>
          </el-popover>
        </div>
      </div>
    </div>
    <span class="dashboard-queue__count">{{ item.processing_count }}</span>
  </div>
</template>

<script setup lang="ts">
import { formatModelPair } from "../state/format";
import {
  hiddenQueueModels,
  queueModelKey,
  queueModelOverflowCount,
  visibleQueueModels,
  type QueueChannel,
} from "../state/queue";

/**
 * 单个渠道处理中队列项（首屏列表与「查看更多」弹层复用同一份标记）。
 * `popover` 只控制间距样式，不改变交互。
 */
defineProps<{
  item: QueueChannel;
  popover?: boolean;
}>();
</script>

<style scoped>
.dashboard-queue__item {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  align-items: start;
  gap: 12px;
  min-height: 44px;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  background: var(--el-fill-color-lighter);
}

.dashboard-queue__item--popover + .dashboard-queue__item--popover {
  margin-top: 8px;
}

.dashboard-queue__content {
  display: flex;
  flex-direction: column;
  gap: 6px;
  min-width: 0;
}

.dashboard-queue__name {
  min-width: 0;
  color: var(--el-text-color-primary);
  font-size: 14px;
  font-weight: 500;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dashboard-queue__models {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}

.dashboard-queue__model {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  align-items: center;
  gap: 8px;
  min-width: 0;
  color: var(--el-text-color-secondary);
  font-size: 12px;
  line-height: 1.35;
}

.dashboard-queue__model-name {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dashboard-queue__model-count {
  color: var(--el-color-primary);
  font-weight: 600;
}

.dashboard-queue__model-more {
  color: var(--el-text-color-placeholder);
  font-size: 12px;
  line-height: 1.35;
}

.dashboard-queue__model-more-button {
  height: auto;
  min-height: 0;
  padding: 0;
  color: var(--el-text-color-placeholder);
  font-size: 12px;
  line-height: 1.35;
}

.dashboard-queue-model-popover {
  display: flex;
  flex-direction: column;
  gap: 6px;
  max-height: 240px;
  overflow: auto;
}

.dashboard-queue__model--popover {
  padding: 6px 8px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.dashboard-queue__count {
  color: var(--el-color-primary);
  font-size: 18px;
  font-weight: 700;
  line-height: 1;
}

@media (max-width: 600px) {
  .dashboard-queue__model-name {
    overflow-wrap: anywhere;
  }
}
</style>

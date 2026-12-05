<template>
  <div class="dashboard-card">
    <div class="dashboard-card__header">
      <span>{{ title }}</span>
      <slot name="actions" />
      <span v-if="unit" class="dashboard-card__unit">{{ unit }}</span>
    </div>
    <slot />
  </div>
</template>

<script setup lang="ts">
/**
 * 图表卡片外壳：标题 + 右侧操作/单位 + 图表容器 slot。
 *
 * 图表容器的 ref 留在页面（父级）里，保证初始化时机与旧的单文件实现一致；
 * 这里只负责视觉结构，避免每个卡片重复 header 标记。
 */
defineProps<{
  title: string;
  unit?: string;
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

.dashboard-card__unit {
  color: var(--el-text-color-secondary);
  font-size: 12px;
  font-weight: 400;
}
</style>

<template>
  <div class="dashboard-summary-grid">
    <div
      v-for="card in cards"
      :key="card.key"
      class="dashboard-summary-card"
      :class="`dashboard-summary-card--${card.tone}`"
    >
      <div class="dashboard-summary-card__icon">
        <el-icon><component :is="iconOf(card.iconName)" /></el-icon>
      </div>
      <div class="dashboard-summary-card__title">{{ card.title }}</div>
      <div class="dashboard-summary-card__value">{{ card.value }}</div>
      <div class="dashboard-summary-card__meta">{{ card.meta }}</div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { Box, Coin, DataLine, Lightning, Timer } from "@element-plus/icons-vue";
import type { Component } from "vue";
import type { SummaryCard } from "../state/stats";

/** 汇总指标卡：只负责展示，数值/文案由 state 层纯函数生成。 */
defineProps<{
  cards: SummaryCard[];
}>();

const ICON_MAP: Record<SummaryCard["iconName"], Component> = {
  "data-line": DataLine,
  box: Box,
  coin: Coin,
  timer: Timer,
  lightning: Lightning,
};

function iconOf(name: SummaryCard["iconName"]): Component {
  return ICON_MAP[name] ?? DataLine;
}
</script>

<style scoped>
.dashboard-summary-grid {
  display: grid;
  grid-template-columns: repeat(5, minmax(180px, 1fr));
  gap: 16px;
  margin-bottom: 16px;
}

.dashboard-summary-card {
  position: relative;
  min-height: 124px;
  box-sizing: border-box;
  padding: 20px 18px 16px;
  border: 1px solid var(--el-border-color-light);
  border-radius: 8px;
  background: var(--el-bg-color);
  box-shadow: var(--ocx-card-shadow);
  overflow: hidden;
}

.dashboard-summary-card__icon {
  position: absolute;
  top: 16px;
  right: 16px;
  display: grid;
  place-items: center;
  width: 50px;
  height: 50px;
  border-radius: 8px;
  font-size: 24px;
}

.dashboard-summary-card__title {
  padding-right: 56px;
  color: var(--el-text-color-secondary);
  font-size: 15px;
  font-weight: 700;
}

.dashboard-summary-card__value {
  margin-top: 28px;
  color: var(--el-text-color-primary);
  font-size: 18px;
  font-weight: 700;
  line-height: 1.1;
  white-space: nowrap;
}

.dashboard-summary-card__meta {
  margin-top: 12px;
  color: var(--el-text-color-secondary);
  font-size: 10px;
  line-height: 1.4;
  white-space: normal;
  overflow-wrap: anywhere;
}

.dashboard-summary-card--blue .dashboard-summary-card__icon {
  background: #eef5ff;
  color: #356fc7;
}

html.dark .dashboard-summary-card--blue .dashboard-summary-card__icon {
  background: rgba(56, 189, 248, 0.15);
  color: #38bdf8;
}

.dashboard-summary-card--cyan .dashboard-summary-card__icon {
  background: #eef7fb;
  color: #337ea3;
}

html.dark .dashboard-summary-card--cyan .dashboard-summary-card__icon {
  background: rgba(6, 182, 212, 0.15);
  color: #22d3ee;
}

.dashboard-summary-card--green .dashboard-summary-card__icon {
  background: #edf8f0;
  color: #32865c;
}

html.dark .dashboard-summary-card--green .dashboard-summary-card__icon {
  background: rgba(34, 197, 94, 0.15);
  color: #4ade80;
}

.dashboard-summary-card--red .dashboard-summary-card__icon {
  background: #fff0f0;
  color: #d9504f;
}

html.dark .dashboard-summary-card--red .dashboard-summary-card__icon {
  background: rgba(239, 68, 68, 0.15);
  color: #f87171;
}

.dashboard-summary-card--green .dashboard-summary-card__value {
  color: var(--el-color-success);
}

.dashboard-summary-card--red .dashboard-summary-card__value {
  color: var(--el-text-color-primary);
}

@media (max-width: 900px) {
  .dashboard-summary-grid {
    grid-template-columns: 1fr;
  }
}

@media (min-width: 901px) and (max-width: 1400px) {
  .dashboard-summary-grid {
    grid-template-columns: repeat(2, minmax(240px, 1fr));
  }
}

@media (max-width: 600px) {
  .dashboard-summary-card__meta {
    overflow-wrap: anywhere;
  }
}
</style>

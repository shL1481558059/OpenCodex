<template>
  <el-dialog
    v-model="visible"
    :title="title"
    width="1080px"
    :fullscreen="isMobile"
    class="channel-mobile-dialog channel-pricing-dialog"
  >
    <el-table
      v-if="!isMobile"
      v-loading="channelPricingLoading"
      :data="channelPricingRows"
      :row-key="channelPricingRowKey"
      max-height="520"
      empty-text="暂无上游模型"
    >
      <el-table-column prop="request_model" label="请求模型" min-width="190" show-overflow-tooltip />
      <el-table-column prop="upstream_model" label="上游模型" min-width="190" show-overflow-tooltip />
      <el-table-column label="状态" width="110">
        <template #default="{ row }">
          <el-tag :type="row.overridden ? 'warning' : 'info'">
            {{ row.overridden ? "覆盖全局" : "继承全局" }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column label="模型信息" min-width="260" show-overflow-tooltip>
        <template #default="{ row }">
          {{ formatChannelPricingModel(row) }}
        </template>
      </el-table-column>
      <el-table-column label="上下文窗口" width="130" align="right">
        <template #default="{ row }">{{ contextWindowSummary(effectiveChannelModel(row)) }}</template>
      </el-table-column>
      <el-table-column label="输入" width="115" align="right">
        <template #default="{ row }">{{ pricingRuleSummary(effectiveChannelModel(row), "input") }}</template>
      </el-table-column>
      <el-table-column label="输出" width="115" align="right">
        <template #default="{ row }">{{ pricingRuleSummary(effectiveChannelModel(row), "output") }}</template>
      </el-table-column>
      <el-table-column label="缓存写" width="115" align="right">
        <template #default="{ row }">{{ pricingRuleSummary(effectiveChannelModel(row), "cache_write") }}</template>
      </el-table-column>
      <el-table-column label="缓存读" width="115" align="right">
        <template #default="{ row }">{{ pricingRuleSummary(effectiveChannelModel(row), "cache_read") }}</template>
      </el-table-column>
      <el-table-column label="Catalog" width="100" align="center">
        <template #default="{ row }">
          <el-tag size="small" :type="row.overridden ? 'warning' : 'info'">
            {{ catalogSourceLabel(row) }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column label="操作" width="210" align="center" fixed="right">
        <template #default="{ row }">
          <div class="inline-actions channel-table-actions">
            <el-button size="small" :icon="Edit" @click="emit('edit', row)">编辑</el-button>
            <el-popconfirm
              v-if="row.overridden && row.override_model?.id"
              title="恢复为全局配置？"
              @confirm="emit('restore', row)"
            >
              <template #reference>
                <el-button
                  size="small"
                  :icon="Refresh"
                  :loading="channelPricingRestoringId === row.override_model.id"
                >
                  恢复默认
                </el-button>
              </template>
            </el-popconfirm>
          </div>
        </template>
      </el-table-column>
    </el-table>
    <div v-else v-loading="channelPricingLoading" class="pricing-model-list">
      <div v-if="channelPricingRows.length === 0" class="model-mapping-empty">暂无上游模型</div>
      <article v-for="row in channelPricingRows" :key="channelPricingRowKey(row)" class="pricing-model-card">
        <div class="pricing-model-card__header">
          <strong>{{ row.request_model }}</strong>
          <el-tag size="small" :type="row.overridden ? 'warning' : 'info'">
            {{ row.overridden ? "覆盖全局" : "继承全局" }}
          </el-tag>
        </div>
        <div class="pricing-model-card__info">上游模型：{{ row.upstream_model || "-" }}</div>
        <div class="pricing-model-card__info">{{ formatChannelPricingModel(row) }}</div>
        <div class="pricing-model-card__info">上下文窗口：{{ contextWindowSummary(effectiveChannelModel(row)) }}</div>
        <div class="pricing-model-card__info">Catalog：{{ catalogSourceLabel(row) }}</div>
        <dl class="pricing-model-card__rules">
          <div><dt>输入</dt><dd>{{ pricingRuleSummary(effectiveChannelModel(row), "input") }}</dd></div>
          <div><dt>输出</dt><dd>{{ pricingRuleSummary(effectiveChannelModel(row), "output") }}</dd></div>
          <div><dt>缓存写</dt><dd>{{ pricingRuleSummary(effectiveChannelModel(row), "cache_write") }}</dd></div>
          <div><dt>缓存读</dt><dd>{{ pricingRuleSummary(effectiveChannelModel(row), "cache_read") }}</dd></div>
        </dl>
        <div class="mobile-channel-card__actions">
          <el-button size="small" :icon="Edit" @click="emit('edit', row)">编辑</el-button>
          <el-popconfirm
            v-if="row.overridden && row.override_model?.id"
            title="恢复为全局配置？"
            @confirm="emit('restore', row)"
          >
            <template #reference>
              <el-button
                size="small"
                :icon="Refresh"
                :loading="channelPricingRestoringId === row.override_model.id"
              >
                恢复默认
              </el-button>
            </template>
          </el-popconfirm>
        </div>
      </article>
    </div>

    <template #footer>
      <div class="drawer-footer">
        <el-button @click="visible = false">关闭</el-button>
        <el-button :icon="Refresh" :loading="channelPricingLoading" @click="emit('refresh')">刷新</el-button>
      </div>
    </template>
  </el-dialog>
</template>

<script setup lang="ts">
import { Edit, Refresh } from "@element-plus/icons-vue";
import type { ChannelModelInfoItem } from "../api/channels";
import { effectiveChannelModel } from "@/modules/model-catalog/state/modelEditorState.js";
import {
  catalogSourceLabel,
  channelPricingRowKey,
  contextWindowSummary,
  formatChannelPricingModel,
  pricingRuleSummary,
} from "../state/channelPricing";

defineProps<{
  title: string;
  isMobile: boolean;
  channelPricingRows: ChannelModelInfoItem[];
  channelPricingLoading: boolean;
  channelPricingRestoringId: string;
}>();
const visible = defineModel<boolean>({ required: true });

// 只显示当前模型信息；加载、覆盖和恢复由原定价状态负责。
const emit = defineEmits<{
  edit: [row: ChannelModelInfoItem];
  restore: [row: ChannelModelInfoItem];
  refresh: [];
}>();
</script>

<style scoped>
.pricing-model-list {
  display: grid;
  gap: 10px;
  min-width: 0;
}

.pricing-model-card {
  min-width: 0;
  padding: 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.pricing-model-card__header {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.pricing-model-card__header strong {
  min-width: 0;
  overflow-wrap: anywhere;
}

.pricing-model-card__rules {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px 16px;
  margin: 12px 0;
}

.pricing-model-card__rules > div {
  min-width: 0;
}

.pricing-model-card__rules dt {
  margin-bottom: 3px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.pricing-model-card__rules dd {
  min-width: 0;
  margin: 0;
  overflow-wrap: anywhere;
  font-size: 13px;
}

.mobile-channel-card__actions {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 8px;
}

.mobile-channel-card__actions :deep(.el-button),
.mobile-channel-card__actions :deep(.el-dropdown) {
  width: 100%;
  margin: 0;
}

.model-mapping-empty {
  padding: 24px 12px;
  color: var(--el-text-color-secondary);
  text-align: center;
}

.pricing-model-card__header {
  justify-content: space-between;
  align-items: flex-start;
}

.pricing-model-card__info {
  margin-top: 8px;
  color: var(--el-text-color-secondary);
  font-size: 13px;
  line-height: 1.5;
  overflow-wrap: anywhere;
}

@media (max-width: 767px) {

  .mobile-channel-card__actions :deep(.el-button) {
    padding-right: 8px;
    padding-left: 8px;
  }
}

@media (max-width: 360px) {
  .mobile-channel-card__actions {
    grid-template-columns: 1fr;
  }

  .pricing-model-card__rules {
    grid-template-columns: 1fr;
  }
}
</style>

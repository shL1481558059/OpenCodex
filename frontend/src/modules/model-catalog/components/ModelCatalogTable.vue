<template>
  <div class="table-area">
    <el-table v-if="!isMobile" v-loading="modelsLoading" :data="pagedModels" row-key="id" style="width: 100%" empty-text="暂无模型信息">
      <el-table-column width="48" align="center">
        <template #header>
          <el-checkbox :model-value="selectedAll" :indeterminate="selection.length > 0 && !selectedAll" @change="emit('select-all')" />
        </template>
        <template #default="{ row }">
          <el-checkbox :model-value="selection.includes(row.id)" @change="(value: CheckboxValueType) => emit('select-model', row, value as boolean)" />
        </template>
      </el-table-column>
      <el-table-column prop="provider_name" label="供应商" width="120" show-overflow-tooltip />
      <el-table-column prop="model_key" label="模型" min-width="190" show-overflow-tooltip />
      <el-table-column prop="display_name" label="名称" min-width="170" show-overflow-tooltip />
      <el-table-column label="匹配" min-width="220" show-overflow-tooltip>
        <template #default="{ row }">
          <el-tag size="small">{{ formatMatchType(row.match_type) }}</el-tag>
          <span class="match-pattern">{{ matchPatternList(row).join(" / ") || "-" }}</span>
        </template>
      </el-table-column>
      <el-table-column label="输入" width="120" align="right"><template #default="{ row }">{{ pricingSummary(row, "input") }}</template></el-table-column>
      <el-table-column label="输出" width="120" align="right"><template #default="{ row }">{{ pricingSummary(row, "output") }}</template></el-table-column>
      <el-table-column label="缓存写" width="120" align="right"><template #default="{ row }">{{ pricingSummary(row, "cache_write") }}</template></el-table-column>
      <el-table-column label="缓存读" width="120" align="right"><template #default="{ row }">{{ pricingSummary(row, "cache_read") }}</template></el-table-column>
      <el-table-column label="状态" width="90">
        <template #default="{ row }"><el-tag :type="row.enabled === false ? 'warning' : 'success'">{{ row.enabled === false ? "停用" : "启用" }}</el-tag></template>
      </el-table-column>
      <el-table-column prop="source" label="来源" width="140" show-overflow-tooltip />
      <el-table-column label="操作" width="280" align="center" fixed="right">
        <template #default="{ row }">
          <div class="inline-actions channel-table-actions">
            <el-button size="small" :icon="Edit" @click="emit('edit', row)">编辑</el-button>
            <el-button size="small" :icon="DocumentCopy" @click="emit('copy', row)">复制</el-button>
            <el-popconfirm :title="row.enabled === false ? `删除模型 ${row.model_key}？删除后不可恢复` : `停用模型 ${row.model_key}？`" @confirm="emit('remove', row)">
              <template #reference><el-button size="small" type="danger" :icon="Delete">{{ row.enabled === false ? "删除" : "停用" }}</el-button></template>
            </el-popconfirm>
          </div>
        </template>
      </el-table-column>
    </el-table>
    <div v-else v-loading="modelsLoading" class="mobile-model-list">
      <article v-for="model in pagedModels" :key="model.id" class="model-card">
        <el-checkbox :model-value="selection.includes(model.id)" class="model-card-select"
          @change="(value: CheckboxValueType) => emit('select-model', model, value as boolean)" />
        <div class="model-card-header">
          <div class="model-card-title-wrap">
            <strong class="model-card-title">{{ model.display_name || model.model_key }}</strong>
            <span class="model-card-key">{{ model.model_key }}</span>
          </div>
          <el-tag :type="model.enabled === false ? 'warning' : 'success'" size="small">{{ model.enabled === false ? "停用" : "启用" }}</el-tag>
        </div>
        <dl class="model-card-meta">
          <div><dt>供应商</dt><dd>{{ model.provider_name || model.provider_code || "-" }}</dd></div>
          <div><dt>来源</dt><dd>{{ model.source || "-" }}</dd></div>
        </dl>
        <div class="model-card-match">
          <el-tag size="small">{{ formatMatchType(model.match_type) }}</el-tag>
          <span>{{ matchPatternList(model).join(" / ") || "-" }}</span>
        </div>
        <dl class="model-card-pricing">
          <div><dt>输入</dt><dd>{{ pricingSummary(model, "input") }}</dd></div>
          <div><dt>输出</dt><dd>{{ pricingSummary(model, "output") }}</dd></div>
          <div><dt>缓存写</dt><dd>{{ pricingSummary(model, "cache_write") }}</dd></div>
          <div><dt>缓存读</dt><dd>{{ pricingSummary(model, "cache_read") }}</dd></div>
        </dl>
        <div class="model-card-actions">
          <el-button :icon="Edit" @click="emit('edit', model)">编辑</el-button>
          <el-button :icon="DocumentCopy" @click="emit('copy', model)">复制</el-button>
          <el-popconfirm :title="model.enabled === false ? `删除模型 ${model.model_key}？删除后不可恢复` : `停用模型 ${model.model_key}？`" @confirm="emit('remove', model)">
            <template #reference><el-button type="danger" :icon="Delete">{{ model.enabled === false ? "删除" : "停用" }}</el-button></template>
          </el-popconfirm>
        </div>
      </article>
      <el-empty v-if="!modelsLoading && pagedModels.length === 0" description="暂无模型信息" />
    </div>
    <div class="pagination-wrap">
      <el-pagination v-if="!isMobile" v-model:current-page="page" v-model:page-size="pageSize"
        layout="total, sizes, prev, pager, next" :page-sizes="[25, 50, 100]" :total="total" />
      <div v-else class="mobile-pagination">
        <span>共 {{ total }} 项</span>
        <el-pagination v-model:current-page="page" :page-size="pageSize" :pager-count="5" layout="prev, pager, next" :total="total" />
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { Delete, DocumentCopy, Edit } from "@element-plus/icons-vue";
import type { CheckboxValueType } from "element-plus";
import type { ModelInfo } from "../api/modelCatalog";
import {
  formatModelMatchType as formatMatchType, modelMatchPatternList as matchPatternList,
  modelPricingSummary as pricingSummary,
} from "../state/modelCatalogPresentation";

defineProps<{
  pagedModels: ModelInfo[];
  modelsLoading: boolean;
  selection: readonly string[];
  selectedAll: boolean;
  isMobile: boolean;
  total: number;
}>();
const page = defineModel<number>("page", { required: true });
const pageSize = defineModel<number>("pageSize", { required: true });
// 页面持有原切片、全量选择和 URL；checkbox 默认布尔值只作类型声明，原值不转换。
const emit = defineEmits<{
  "select-all": []; "select-model": [model: ModelInfo, checked: boolean];
  edit: [model: ModelInfo]; copy: [model: ModelInfo]; remove: [model: ModelInfo];
}>();
</script>

<style scoped>


.match-pattern {
  margin-left: 8px;
}

.model-card-select {
  margin-bottom: 8px;
}

.mobile-model-list {
  display: none;
}

@media (max-width: 767px) {

  .mobile-model-list {
    display: grid;
    gap: 12px;
    min-height: 96px;
  }

  .model-card {
    min-width: 0;
    padding: 14px;
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
    background: var(--el-bg-color);
  }

  .model-card-header {
    display: flex;
    align-items: flex-start;
    justify-content: space-between;
    gap: 12px;
  }

  .model-card-title-wrap {
    display: grid;
    min-width: 0;
    gap: 4px;
  }

  .model-card-title,
  .model-card-key,
  .model-card-match span,
  .model-card-meta dd {
    overflow-wrap: anywhere;
  }

  .model-card-title {
    color: var(--el-text-color-primary);
    font-size: 16px;
    line-height: 1.4;
  }

  .model-card-key {
    color: var(--el-text-color-secondary);
    font-family: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
    font-size: 12px;
    line-height: 1.45;
  }

  .model-card-meta,
  .model-card-pricing {
    display: grid;
    margin: 14px 0 0;
  }

  .model-card-meta {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 10px 16px;
  }

  .model-card-meta div,
  .model-card-pricing div {
    min-width: 0;
  }

  .model-card-meta dt,
  .model-card-pricing dt {
    margin-bottom: 3px;
    color: var(--el-text-color-secondary);
    font-size: 12px;
  }

  .model-card-meta dd,
  .model-card-pricing dd {
    margin: 0;
    color: var(--el-text-color-primary);
    font-size: 14px;
    line-height: 1.45;
  }

  .model-card-match {
    display: flex;
    align-items: flex-start;
    gap: 8px;
    min-width: 0;
    margin-top: 14px;
    padding-top: 12px;
    border-top: 1px solid var(--el-border-color-lighter);
    color: var(--el-text-color-regular);
    font-size: 13px;
    line-height: 24px;
  }

  .model-card-match span {
    min-width: 0;
  }

  .model-card-pricing {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 10px 16px;
    padding: 12px;
    border-radius: 4px;
    background: var(--el-fill-color-light);
  }

  .model-card-pricing dd {
    font-variant-numeric: tabular-nums;
  }

  .model-card-actions {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
    margin-top: 14px;
  }

  .model-card-actions > :deep(.el-button),
  .model-card-actions > :deep(.el-tooltip__trigger) {
    width: 100%;
    min-height: 44px;
    margin-left: 0;
  }

  .pagination-wrap {
    margin-top: 16px;
  }

  .mobile-pagination {
    display: grid;
    justify-items: center;
    gap: 8px;
    width: 100%;
    color: var(--el-text-color-secondary);
    font-size: 13px;
  }

  .mobile-pagination :deep(.el-pagination) {
    display: flex;
    justify-content: center;
    max-width: 100%;
  }

  .mobile-pagination :deep(.btn-prev),
  .mobile-pagination :deep(.btn-next),
  .mobile-pagination :deep(.el-pager li) {
    min-width: 32px;
    margin: 0;
  }
}

@media (max-width: 380px) {
  .model-card-meta,
  .model-card-pricing {
    grid-template-columns: 1fr;
  }
}
</style>

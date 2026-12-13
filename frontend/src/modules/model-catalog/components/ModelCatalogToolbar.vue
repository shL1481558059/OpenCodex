<template>
  <div class="toolbar">
    <div>
      <h2>模型信息</h2>
      <div class="text-muted">全局模型目录与计费规则</div>
    </div>
    <div class="toolbar-actions">
      <el-input v-model="filters.query" class="toolbar-query" clearable placeholder="搜索模型、名称、匹配键"
        @keyup.enter="emit('load')" @clear="emit('load')" />
      <el-select v-model="filters.enabled" class="toolbar-status" clearable placeholder="状态" @change="emit('load')">
        <el-option label="启用" :value="true" />
        <el-option label="停用" :value="false" />
      </el-select>
      <template v-if="selectedCount > 0">
        <el-button class="batch-action-button" :icon="Select" :loading="batchAction === 'enable'" @click="emit('batch-enable')">批量启用 ({{ selectedCount }})</el-button>
        <el-button class="batch-action-button" :icon="CircleClose" :loading="batchAction === 'disable'" @click="emit('batch-disable')">批量停用 ({{ selectedCount }})</el-button>
        <el-button class="batch-action-button batch-delete-button" type="danger" :icon="Delete" :loading="batchAction === 'delete'" @click="emit('batch-delete')">批量删除 ({{ selectedCount }})</el-button>
        <el-button :icon="Close" @click="emit('clear-selection')">清空</el-button>
      </template>
      <el-button :icon="Search" @click="emit('load')">搜索</el-button>
      <el-button :icon="Refresh" @click="emit('refresh')">刷新</el-button>
      <el-button :icon="Download" :loading="catalogExporting" @click="emit('export')">导出</el-button>
      <el-dropdown trigger="click" @command="emit('import-command', $event)">
        <el-button :icon="Upload" :loading="catalogImporting || catalogSyncing">
          导入<el-icon class="el-icon--right"><ArrowDown /></el-icon>
        </el-button>
        <template #dropdown>
          <el-dropdown-menu>
            <el-dropdown-item command="sync" :icon="RefreshRight">同步最新模型</el-dropdown-item>
            <el-dropdown-item command="file" :icon="Upload">导入本地 json</el-dropdown-item>
          </el-dropdown-menu>
        </template>
      </el-dropdown>
      <el-button :icon="Plus" @click="emit('create-provider', false)">新增供应商</el-button>
      <el-button class="create-model-button" type="primary" :icon="Plus" :loading="providersLoading" @click="emit('create-model')">新增模型</el-button>
    </div>
    <input :ref="fileInputRef" type="file" accept="application/json,.json" class="catalog-file-input" @change="emit('file-change', $event)" />
  </div>
</template>

<script setup lang="ts">
import type { ComponentPublicInstance } from "vue";
import { ArrowDown, CircleClose, Close, Delete, Download, Plus, Refresh, RefreshRight, Search, Select, Upload } from "@element-plus/icons-vue";
import type { ModelBatchAction } from "../api/modelCatalog";
import type { ModelCatalogFilters } from "../state/modelCatalogQuery";

defineProps<{
  filters: ModelCatalogFilters;
  selectedCount: number;
  batchAction: "" | ModelBatchAction;
  catalogExporting: boolean;
  catalogImporting: boolean;
  catalogSyncing: boolean;
  providersLoading: boolean;
  fileInputRef: (element: Element | ComponentPublicInstance | null) => void;
}>();
// 页面继续持有草稿/命令和原文件 Ref；这里只绑定输入与发出操作。
const emit = defineEmits<{
  load: []; refresh: []; export: []; "import-command": [command: string];
  "batch-enable": []; "batch-disable": []; "batch-delete": []; "clear-selection": [];
  "create-provider": [continueToModel: boolean]; "create-model": []; "file-change": [event: Event];
}>();
</script>

<style scoped>
.toolbar-query { width: 260px; }
.toolbar-status { width: 120px; }
.batch-action-button { margin-left: 8px; }
.batch-delete-button { margin-left: 8px; }
.catalog-file-input { display: none; }

@media (max-width: 767px) {
  .model-catalog-page .toolbar {
    display: block;
    margin-bottom: 16px;
  }
  .model-catalog-page .toolbar-actions {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
    width: 100%;
    margin-top: 16px;
  }
  .toolbar-query { grid-column: 1 / -1; width: 100%; }
  .toolbar-status { width: 100%; }
  .model-catalog-page .toolbar-actions > :deep(.el-button) {
    width: 100%;
    min-height: 44px;
    margin-left: 0;
  }
  .create-model-button { grid-column: 1 / -1; }
  .model-catalog-page .toolbar-actions > :deep(.el-input),
  .model-catalog-page .toolbar-actions > :deep(.el-select) {
    min-width: 0;
  }
}
</style>

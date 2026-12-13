<template>
  <el-dialog v-model="visible" class="catalog-import-dialog" :title="catalogDialogTitle"
    :width="isMobile ? undefined : '620px'" :fullscreen="isMobile" :before-close="beforeClose">
    <template v-if="catalogImportState.phase === 'preview'">
      <template v-if="catalogImportState.origin === 'overwrite'">
        <el-alert type="warning" show-icon :closable="false" title="覆盖已有模型"
          description="将按远端改写已存在模型的名称、匹配规则、能力与价格，本地修改不可恢复；启用状态、供应商信息、本地独有模型不受影响。" />
      </template>
      <template v-else>
        <el-alert type="success" show-icon :closable="false" title="预检通过，等待确认"
          description="确认后写入数据库，未确认前不修改任何数据。" />
      </template>
      <dl v-if="catalogImportState.origin !== 'sync' || (catalogImportState.dryRun?.models?.created || 0) > 0" class="catalog-import-summary">
        <div>
          <dt>供应商</dt>
          <dd>新增 {{ catalogImportState.dryRun?.providers?.created || 0 }}，无变化 {{ catalogImportState.dryRun?.providers?.unchanged || 0 }}</dd>
        </div>
        <div>
          <dt>模型</dt>
          <dd>
            新增 {{ catalogImportState.dryRun?.models?.created || 0 }}
            <template v-if="catalogImportState.origin === 'overwrite'">，覆盖 {{ (catalogImportState.dryRun?.overwritten_model_keys || []).length }}</template>
            <template v-else>，跳过 {{ catalogImportState.dryRun?.skipped || 0 }}</template>
          </dd>
        </div>
      </dl>
      <div v-if="catalogImportState.origin !== 'file'" class="catalog-import-keys">
        <template v-if="(catalogImportState.dryRun?.created_model_keys || []).length > 0">
          <div class="catalog-import-key-section">
            <span class="catalog-import-key-label">新增模型</span>
            <div class="catalog-import-key-list">
              <el-tag v-for="key in (catalogImportState.dryRun?.created_model_keys || []).slice(0, 20)" :key="key" size="small" type="success">{{ key }}</el-tag>
              <span v-if="(catalogImportState.dryRun?.created_model_keys || []).length > 20" class="catalog-import-key-more">等 {{ (catalogImportState.dryRun?.created_model_keys || []).length }} 条</span>
            </div>
          </div>
        </template>
        <template v-if="catalogImportState.origin === 'overwrite' && (catalogImportState.dryRun?.overwritten_model_keys || []).length > 0">
          <div class="catalog-import-key-section">
            <span class="catalog-import-key-label">覆盖模型</span>
            <div class="catalog-import-key-list">
              <el-tag v-for="key in (catalogImportState.dryRun?.overwritten_model_keys || []).slice(0, 20)" :key="key" size="small" type="warning">{{ key }}</el-tag>
              <span v-if="(catalogImportState.dryRun?.overwritten_model_keys || []).length > 20" class="catalog-import-key-more">等 {{ (catalogImportState.dryRun?.overwritten_model_keys || []).length }} 条</span>
            </div>
          </div>
        </template>
        <template v-if="catalogImportState.origin === 'sync' && (catalogImportState.dryRun?.skipped || 0) > 0">
          <div class="catalog-import-key-section">
            <span class="catalog-import-key-label">跳过模型</span>
            <div class="catalog-import-key-list">
              <el-tag v-for="key in (catalogImportState.dryRun?.skipped_model_keys || []).slice(0, 20)" :key="key" size="small" type="info">{{ key }}</el-tag>
              <span v-if="(catalogImportState.dryRun?.skipped_model_keys || []).length > 20" class="catalog-import-key-more">等 {{ (catalogImportState.dryRun?.skipped_model_keys || []).length }} 条</span>
            </div>
          </div>
        </template>
      </div>
      <div v-if="catalogImportState.origin === 'overwrite'" class="catalog-overwrite-confirm">
        <el-checkbox v-model="catalogImportState.overwriteConfirmed">我已了解本地修改将被覆盖</el-checkbox>
      </div>
    </template>
    <template v-else-if="catalogImportState.phase === 'confirm'">
      <el-alert type="info" show-icon :closable="false" title="即将从远端同步模型目录"
        description="将拉取远端目录并与本地对比，确认前不会修改任何数据。" />
      <div class="catalog-sync-confirm"><el-checkbox v-model="syncOverwrite">覆盖已有模型</el-checkbox></div>
      <el-alert v-if="syncOverwrite" type="warning" show-icon :closable="false" title="覆盖模式"
        description="将按远端改写已存在模型的名称、匹配规则、能力与价格，本地修改不可恢复；启用状态、供应商信息、本地独有模型不受影响。" />
    </template>
    <template v-else-if="catalogImportState.phase === 'loading'">
      <div class="catalog-import-loading" v-loading="true" element-loading-text="正在拉取远端目录…"><div class="catalog-import-loading-spacer"></div></div>
    </template>
    <template v-else-if="catalogImportState.phase === 'done'">
      <el-alert type="success" show-icon :closable="false" title="导入完成" description="供应商和模型列表已刷新。" />
    </template>
    <template v-else>
      <el-alert type="error" show-icon :closable="false" title="导入失败" :description="catalogImportState.errors[0] || '请检查文件后重试'" />
    </template>
    <template #footer>
      <div class="drawer-footer">
        <el-button :disabled="catalogImportBusy" @click="emit('close')">取消</el-button>
        <el-button v-if="catalogImportState.phase === 'confirm'" type="primary" :loading="catalogSyncing" @click="emit('begin-sync')">开始同步</el-button>
        <el-button v-if="catalogImportState.origin === 'overwrite' && catalogImportState.phase === 'preview'" :loading="catalogExporting" @click="emit('export')">先导出当前目录</el-button>
        <el-button v-if="catalogImportState.phase === 'preview'" type="primary" :loading="catalogImporting || catalogSyncing"
          :disabled="catalogImportState.origin === 'overwrite' && !catalogImportState.overwriteConfirmed" @click="emit('confirm')">确认导入</el-button>
        <el-button v-else-if="catalogImportState.phase === 'done'" @click="emit('close')">完成</el-button>
      </div>
    </template>
  </el-dialog>
</template>

<script setup lang="ts">
import type { DialogBeforeCloseFn } from "element-plus";
import type { ModelCatalogImportState } from "../types";

defineProps<{
  catalogImportState: ModelCatalogImportState;
  catalogDialogTitle: string;
  isMobile: boolean;
  catalogImportBusy: boolean;
  catalogSyncing: boolean;
  catalogExporting: boolean;
  catalogImporting: boolean;
  beforeClose: DialogBeforeCloseFn;
}>();
const visible = defineModel<boolean>({ required: true });
const syncOverwrite = defineModel<boolean>("syncOverwrite", { required: true });
// 预览/提交状态、取消和关闭均归原控制器，展示不重建状态或自动收尾。
const emit = defineEmits<{ close: []; "begin-sync": []; export: []; confirm: [] }>();
</script>

<style scoped>


.catalog-import-summary {
  display: grid;
  gap: 8px;
  margin-top: 16px;
}

.catalog-import-summary > div {
  display: flex;
  justify-content: space-between;
  gap: 16px;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.catalog-import-summary dt {
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

.catalog-import-summary dd {
  margin: 0;
  font-size: 14px;
  text-align: right;
}

.catalog-import-keys {
  margin-top: 12px;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.catalog-import-key-section {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.catalog-import-key-label {
  font-size: 13px;
  color: var(--el-text-color-secondary);
}

.catalog-import-key-list {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.catalog-import-key-more {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  align-self: center;
}

.catalog-overwrite-confirm {
  margin-top: 16px;
  padding: 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color-page);
}

.catalog-sync-confirm {
  margin: 16px 0;
}

.catalog-import-loading {
  min-height: 120px;
  display: flex;
  align-items: center;
  justify-content: center;
}

.catalog-import-loading-spacer {
  height: 80px;
}

@media (max-width: 767px) {
  .catalog-import-summary > div {
    flex-direction: column;
    gap: 4px;
  }

  .catalog-import-summary dd {
    text-align: left;
  }
}
</style>

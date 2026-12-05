<template>
  <div class="model-catalog-page">
    <div class="toolbar">
      <div>
        <h2>模型信息</h2>
        <div class="text-muted">全局模型目录与计费规则</div>
      </div>
      <div class="toolbar-actions">
        <el-input
          v-model="filters.query"
          class="toolbar-query"
          clearable
          placeholder="搜索模型、名称、匹配键"
          @keyup.enter="loadModels"
          @clear="loadModels"
        />
        <el-select v-model="filters.enabled" class="toolbar-status" clearable placeholder="状态" @change="loadModels">
          <el-option label="启用" :value="true" />
          <el-option label="停用" :value="false" />
        </el-select>
        <template v-if="selectedModels.length > 0">
          <el-button
            class="batch-action-button"
            :icon="Select"
            :loading="batchAction === 'enable'"
            @click="batchEnable"
          >批量启用 ({{ selectedModels.length }})</el-button>
          <el-button
            class="batch-action-button"
            :icon="CircleClose"
            :loading="batchAction === 'disable'"
            @click="batchDisable"
          >批量停用 ({{ selectedModels.length }})</el-button>
          <el-button
            class="batch-action-button batch-delete-button"
            type="danger"
            :icon="Delete"
            :loading="batchAction === 'delete'"
            @click="batchDelete"
          >批量删除 ({{ selectedModels.length }})</el-button>
          <el-button :icon="Close" @click="clearSelection">清空</el-button>
        </template>
        <el-button :icon="Search" @click="loadModels">搜索</el-button>
        <el-button :icon="Refresh" @click="loadAll">刷新</el-button>
        <el-button :icon="Download" :loading="catalogExporting" @click="exportCatalog">导出</el-button>
        <el-dropdown trigger="click" @command="handleCatalogImportCommand">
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
        <el-button :icon="Plus" @click="openProviderDialog(false)">新增供应商</el-button>
        <el-button
          class="create-model-button"
          type="primary"
          :icon="Plus"
          :loading="providersLoading"
          @click="openModelDialog()"
        >新增模型</el-button>
      </div>
      <input
        ref="catalogFileInput"
        type="file"
        accept="application/json,.json"
        class="catalog-file-input"
        @change="handleCatalogFileSelected"
      />
    </div>

    <div v-if="isMobile" class="mobile-provider-filter">
      <span class="mobile-provider-label">供应商</span>
      <el-select v-model="activeProvider" aria-label="供应商筛选">
        <el-option label="全部供应商" value="all" />
        <el-option
          v-for="provider in providers"
          :key="provider.code"
          :label="provider.name"
          :value="provider.code"
        />
      </el-select>
    </div>
    <el-tabs v-else v-model="activeProvider" class="provider-tabs">
      <el-tab-pane label="全部" name="all" />
      <el-tab-pane
        v-for="provider in providers"
        :key="provider.code"
        :name="provider.code"
      >
        <template #label>
          <el-dropdown trigger="hover" @command="handleProviderCommand($event, provider)">
            <span class="provider-tab-label">{{ provider.name }}</span>
            <template #dropdown>
              <el-dropdown-menu>
                <el-dropdown-item command="edit" :icon="Edit">编辑</el-dropdown-item>
                <el-dropdown-item command="delete" :icon="Delete">删除</el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>
        </template>
      </el-tab-pane>
    </el-tabs>

    <el-dialog
      v-model="catalogImportVisible"
      class="catalog-import-dialog"
      :title="catalogDialogTitle"
      :width="isMobile ? undefined : '620px'"
      :fullscreen="isMobile"
      :before-close="requestCloseCatalogImportDialog"
    >
      <template v-if="catalogImportState.phase === 'preview'">
        <template v-if="catalogImportState.origin === 'overwrite'">
          <el-alert
            type="warning"
            show-icon
            :closable="false"
            title="覆盖已有模型"
            description="将按远端改写已存在模型的名称、匹配规则、能力与价格，本地修改不可恢复；启用状态、供应商信息、本地独有模型不受影响。"
          />
        </template>
        <template v-else>
          <el-alert
            type="success"
            show-icon
            :closable="false"
            title="预检通过，等待确认"
            description="确认后写入数据库，未确认前不修改任何数据。"
          />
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
        <el-alert
          type="info"
          show-icon
          :closable="false"
          title="即将从远端同步模型目录"
          description="将拉取远端目录并与本地对比，确认前不会修改任何数据。"
        />
        <div class="catalog-sync-confirm">
          <el-checkbox v-model="syncOverwrite">覆盖已有模型</el-checkbox>
        </div>
        <el-alert
          v-if="syncOverwrite"
          type="warning"
          show-icon
          :closable="false"
          title="覆盖模式"
          description="将按远端改写已存在模型的名称、匹配规则、能力与价格，本地修改不可恢复；启用状态、供应商信息、本地独有模型不受影响。"
        />
      </template>

      <template v-else-if="catalogImportState.phase === 'loading'">
        <div class="catalog-import-loading" v-loading="true" element-loading-text="正在拉取远端目录…">
          <div class="catalog-import-loading-spacer"></div>
        </div>
      </template>

      <template v-else-if="catalogImportState.phase === 'done'">
        <el-alert type="success" show-icon :closable="false" title="导入完成" description="供应商和模型列表已刷新。" />
      </template>

      <template v-else>
        <el-alert type="error" show-icon :closable="false" title="导入失败" :description="catalogImportState.errors[0] || '请检查文件后重试'" />
      </template>

      <template #footer>
        <div class="drawer-footer">
          <el-button :disabled="catalogImportBusy" @click="closeCatalogImportDialog">取消</el-button>
          <el-button
            v-if="catalogImportState.phase === 'confirm'"
            type="primary"
            :loading="catalogSyncing"
            @click="beginSync"
          >开始同步</el-button>
          <el-button
            v-if="catalogImportState.origin === 'overwrite' && catalogImportState.phase === 'preview'"
            :loading="catalogExporting"
            @click="exportCatalog"
          >先导出当前目录</el-button>
          <el-button
            v-if="catalogImportState.phase === 'preview'"
            type="primary"
            :loading="catalogImporting || catalogSyncing"
            :disabled="catalogImportState.origin === 'overwrite' && !catalogImportState.overwriteConfirmed"
            @click="confirmCatalogImport"
          >确认导入</el-button>
          <el-button v-else-if="catalogImportState.phase === 'done'" @click="closeCatalogImportDialog">完成</el-button>
        </div>
      </template>
    </el-dialog>

    <div class="table-area">
      <el-table
        v-if="!isMobile"
        v-loading="modelsLoading"
        :data="pagedModels"
        row-key="id"
        style="width: 100%"
        empty-text="暂无模型信息"
      >
        <el-table-column width="48" align="center">
          <template #header>
            <el-checkbox
              :model-value="selectedAll"
              :indeterminate="selection.length > 0 && !selectedAll"
              @change="toggleSelectAll"
            />
          </template>
          <template #default="{ row }">
            <el-checkbox
              :model-value="selection.includes(row.id)"
              @change="(value) => toggleModelSelection(row, value)"
            />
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
        <el-table-column label="输入" width="120" align="right">
          <template #default="{ row }">{{ pricingSummary(row, "input") }}</template>
        </el-table-column>
        <el-table-column label="输出" width="120" align="right">
          <template #default="{ row }">{{ pricingSummary(row, "output") }}</template>
        </el-table-column>
        <el-table-column label="缓存写" width="120" align="right">
          <template #default="{ row }">{{ pricingSummary(row, "cache_write") }}</template>
        </el-table-column>
        <el-table-column label="缓存读" width="120" align="right">
          <template #default="{ row }">{{ pricingSummary(row, "cache_read") }}</template>
        </el-table-column>
        <el-table-column label="状态" width="90">
          <template #default="{ row }">
            <el-tag :type="row.enabled === false ? 'warning' : 'success'">
              {{ row.enabled === false ? "停用" : "启用" }}
            </el-tag>
          </template>
        </el-table-column>
       <el-table-column prop="source" label="来源" width="140" show-overflow-tooltip />
        <el-table-column label="操作" width="280" align="center" fixed="right">
        <template #default="{ row }">
          <div class="inline-actions channel-table-actions">
            <el-button size="small" :icon="Edit" @click="openModelDialog(row)">编辑</el-button>
            <el-button size="small" :icon="DocumentCopy" @click="copyModel(row)">复制</el-button>
            <el-popconfirm
              :title="row.enabled === false ? `删除模型 ${row.model_key}？删除后不可恢复` : `停用模型 ${row.model_key}？`"
              @confirm="deleteModel(row)"
            >
              <template #reference>
                <el-button size="small" type="danger" :icon="Delete">
                  {{ row.enabled === false ? "删除" : "停用" }}
                </el-button>
              </template>
            </el-popconfirm>
          </div>
        </template>
      </el-table-column>
    </el-table>

    <div v-else v-loading="modelsLoading" class="mobile-model-list">
      <article v-for="model in pagedModels" :key="model.id" class="model-card">
        <el-checkbox
          :model-value="selection.includes(model.id)"
          class="model-card-select"
          @change="(value) => toggleModelSelection(model, value)"
        />
        <div class="model-card-header">
            <div class="model-card-title-wrap">
              <strong class="model-card-title">{{ model.display_name || model.model_key }}</strong>
              <span class="model-card-key">{{ model.model_key }}</span>
            </div>
            <el-tag :type="model.enabled === false ? 'warning' : 'success'" size="small">
              {{ model.enabled === false ? "停用" : "启用" }}
            </el-tag>
          </div>

          <dl class="model-card-meta">
            <div>
              <dt>供应商</dt>
              <dd>{{ model.provider_name || model.provider_code || "-" }}</dd>
            </div>
            <div>
              <dt>来源</dt>
              <dd>{{ model.source || "-" }}</dd>
            </div>
          </dl>

          <div class="model-card-match">
            <el-tag size="small">{{ formatMatchType(model.match_type) }}</el-tag>
            <span>{{ matchPatternList(model).join(" / ") || "-" }}</span>
          </div>

          <dl class="model-card-pricing">
            <div>
              <dt>输入</dt>
              <dd>{{ pricingSummary(model, "input") }}</dd>
            </div>
            <div>
              <dt>输出</dt>
              <dd>{{ pricingSummary(model, "output") }}</dd>
            </div>
            <div>
              <dt>缓存写</dt>
              <dd>{{ pricingSummary(model, "cache_write") }}</dd>
            </div>
            <div>
              <dt>缓存读</dt>
              <dd>{{ pricingSummary(model, "cache_read") }}</dd>
            </div>
          </dl>

        <div class="model-card-actions">
          <el-button :icon="Edit" @click="openModelDialog(model)">编辑</el-button>
          <el-button :icon="DocumentCopy" @click="copyModel(model)">复制</el-button>
          <el-popconfirm
            :title="model.enabled === false ? `删除模型 ${model.model_key}？删除后不可恢复` : `停用模型 ${model.model_key}？`"
            @confirm="deleteModel(model)"
          >
            <template #reference>
              <el-button type="danger" :icon="Delete">
                {{ model.enabled === false ? "删除" : "停用" }}
              </el-button>
            </template>
          </el-popconfirm>
        </div>
      </article>
        <el-empty v-if="!modelsLoading && pagedModels.length === 0" description="暂无模型信息" />
      </div>

      <div class="pagination-wrap">
        <el-pagination
          v-if="!isMobile"
          v-model:current-page="page"
          v-model:page-size="pageSize"
          layout="total, sizes, prev, pager, next"
          :page-sizes="[25, 50, 100]"
          :total="models.length"
        />
        <div v-else class="mobile-pagination">
          <span>共 {{ models.length }} 项</span>
          <el-pagination
            v-model:current-page="page"
            :page-size="pageSize"
            :pager-count="5"
            layout="prev, pager, next"
            :total="models.length"
          />
        </div>
      </div>
    </div>

    <el-dialog
      v-model="modelDialogVisible"
      class="model-editor-dialog"
      :title="modelDraft.id ? '编辑模型' : '新增模型'"
      :width="isMobile ? undefined : '880px'"
      :fullscreen="isMobile"
      append-to-body
      :before-close="handleModelDialogBeforeClose"
    >
      <ModelEditorForm
        :draft="modelDraft"
        :providers="providers"
        :is-mobile="isMobile"
        v-model:catalog-text="catalogText"
      />

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="requestCloseModelDialog">取消</el-button>
          <el-button type="primary" :loading="modelSaving" @click="saveModel">保存</el-button>
        </div>
      </template>
    </el-dialog>

    <el-dialog
      v-model="providerDialogVisible"
      class="model-catalog-provider-dialog"
      :title="providerDraft.id ? '编辑供应商' : '新增供应商'"
      :width="isMobile ? undefined : '480px'"
      :fullscreen="isMobile"
      :before-close="handleProviderDialogBeforeClose"
    >
      <el-form label-position="top" :model="providerDraft">
        <el-form-item label="供应商编码">
          <el-input v-model="providerDraft.code" autocomplete="off" placeholder="例如 custom-ai" :disabled="!!providerDraft.id" />
        </el-form-item>
        <el-form-item label="显示名称">
          <el-input v-model="providerDraft.name" autocomplete="off" placeholder="例如 Custom AI" />
        </el-form-item>
        <el-row :gutter="16">
          <el-col :xs="24" :span="12">
            <el-form-item label="排序">
              <el-input-number v-model="providerDraft.sort_order" :min="0" :step="10" class="full-width" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :span="12">
            <el-form-item label="状态">
              <el-switch v-model="providerDraft.enabled" />
            </el-form-item>
          </el-col>
        </el-row>
      </el-form>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="requestCloseProviderDialog">取消</el-button>
          <el-button type="primary" :loading="providerSaving" @click="saveProvider">保存</el-button>
        </div>
      </template>
    </el-dialog>
  </div>
</template>


<script setup>
import { onMounted } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { ElMessageBox } from "element-plus/es/components/message-box/index.mjs";
import { ArrowDown, CircleClose, Close, Delete, DocumentCopy, Download, Edit, Plus, Refresh, RefreshRight, Search, Select, Upload } from "@element-plus/icons-vue";
import ModelEditorForm from "../components/ModelEditorForm.vue";
import { useMediaQuery } from "@/shared/composables/useMediaQuery";
import { useUnsavedChanges } from "@/shared/composables/useUnsavedChanges";
import { formatModelMatchType, modelMatchPatternList, modelPricingSummary } from "../state/modelCatalogPresentation";
import { useModelCatalogProviders } from "../composables/useModelCatalogProviders";
import { useModelCatalogModels } from "../composables/useModelCatalogModels";
import { useModelCatalogEditor } from "../composables/useModelCatalogEditor";
import { useModelCatalogBatch } from "../composables/useModelCatalogBatch";
import { useModelCatalogImport } from "../composables/useModelCatalogImport";

// 过渡期保留：routes.ts 仍会向本页传 api prop，集成阶段由 lead 统一移除。
// 页面自身不再使用 props.api，HTTP 一律走 ../api/modelCatalog 的类型化领域 API。
const isMobile = useMediaQuery("(max-width: 767px)");

const providersApi = useModelCatalogProviders();
const modelsApi = useModelCatalogModels();
const batchApi = useModelCatalogBatch({
  selectedModels: modelsApi.selectedModels,
  selectedIds: () => modelsApi.selection.value.slice(),
  clearSelection: modelsApi.clearSelection,
  refreshModels: () => modelsApi.loadModels()
});
const editor = useModelCatalogEditor({
  providers: providersApi.providers,
  providersLoading: providersApi.providersLoading,
  providersLoadFailed: providersApi.providersLoadFailed,
  activeProvider: modelsApi.activeProvider,
  openProviderDialog: (continueToModel = false) => providersApi.openCreateDialog(continueToModel),
  refreshModels: () => modelsApi.loadModels(),
  applyServerModel: modelsApi.applyServerModel
});
const catalogImport = useModelCatalogImport({
  onImported: () => loadAll()
});

const {
  providers,
  providersLoading,
  providerDraft,
  providerDraftDirty,
  providerDialogVisible,
  providerSaving,
  load: loadProviders,
  openCreateDialog: openProviderDialog,
  openEditDialog,
  submit: submitProvider,
  remove: removeProvider
} = providersApi;

const {
  models,
  modelsLoading,
  filters,
  pagedModels,
  selection,
  selectedModels,
  selectedAll,
  activeProvider,
  page,
  pageSize,
  loadModels,
  reconcileProvider,
  removeModel,
  clearSelection,
  toggleModelSelection,
  toggleSelectAll
} = modelsApi;

const {
  batchAction,
  batchEnable,
  batchDisable,
  batchDelete
} = batchApi;

const {
  modelDraft,
  catalogText,
  modelDialogVisible,
  modelSaving,
  modelDraftDirty,
  openModelDialog,
  copyModel,
  saveModel
} = editor;

const {
  catalogImportState,
  catalogImportVisible,
  catalogDialogTitle,
  catalogExporting,
  catalogImporting,
  catalogSyncing,
  catalogImportBusy,
  requestCloseCatalogImportDialog,
  syncOverwrite,
  catalogFileInput,
  exportCatalog,
  handleCatalogFileSelected,
  handleCatalogImportCommand,
  beginSync,
  confirmCatalogImport,
  closeCatalogImportDialog
} = catalogImport;

const formatMatchType = formatModelMatchType;
const matchPatternList = modelMatchPatternList;
const pricingSummary = modelPricingSummary;

async function loadAll() {
  await loadProviders();
  reconcileProvider(providers.value.map((provider) => provider.code));
  await loadModels();
}

/** 首次进入保留 URL 中的页码/筛选；供应商加载后再校准筛选值。 */
async function initializeCatalog() {
  await loadProviders();
  reconcileProvider(providers.value.map((provider) => provider.code));
  await modelsApi.load();
}

async function saveProvider() {
  const result = await submitProvider();
  if (!result) return;
  if (result.created) {
    if (activeProvider.value === result.code) {
      await loadModels();
    } else {
      // 切到新供应商会触发列表重新查询（与旧 watch(activeProvider) 行为一致）。
      activeProvider.value = result.code;
    }
    if (result.continueToModel) openModelDialog();
    return;
  }
  if (activeProvider.value === result.code) await loadModels();
}

function handleProviderCommand(command, provider) {
  if (command === "edit") {
    openEditDialog(provider);
  } else if (command === "delete") {
    void confirmDeleteProvider(provider);
  }
}

async function confirmDeleteProvider(provider) {
  const modelCount = models.value.filter((model) => model.provider_code === provider.code).length;
  if (modelCount > 0) {
    ElMessage.warning(`该供应商下还有 ${modelCount} 个模型，请先删除或迁移模型后再删除供应商`);
    return;
  }
  try {
    await ElMessageBox.confirm(
      `确定删除供应商"${provider.name}"？此操作不可恢复。`,
      "删除供应商",
      { type: "warning", confirmButtonText: "删除", cancelButtonText: "取消" }
    );
  } catch {
    return;
  }
  const removed = await removeProvider(provider);
  if (!removed) return;
  if (activeProvider.value === provider.code) {
    await modelsApi.setProvider("all");
  }
  await loadProviders();
  ElMessage.success("供应商已删除");
}

/** 弹窗/抽屉共用的「放弃未保存修改」确认；取消返回 false。 */
async function confirmDiscardChanges() {
  try {
    await ElMessageBox.confirm("放弃未保存的修改？", "未保存的修改", {
      confirmButtonText: "放弃",
      cancelButtonText: "继续编辑",
      type: "warning"
    });
    return true;
  } catch {
    return false;
  }
}

async function requestCloseModelDialog() {
  if (!modelDraftDirty.value) {
    modelDialogVisible.value = false;
    return;
  }
  if (await confirmDiscardChanges()) modelDialogVisible.value = false;
}

async function handleModelDialogBeforeClose(done) {
  if (!modelDraftDirty.value) {
    done();
    return;
  }
  if (await confirmDiscardChanges()) done();
}

async function requestCloseProviderDialog() {
  if (!providerDraftDirty.value) {
    providerDialogVisible.value = false;
    return;
  }
  if (await confirmDiscardChanges()) providerDialogVisible.value = false;
}

async function handleProviderDialogBeforeClose(done) {
  if (!providerDraftDirty.value) {
    done();
    return;
  }
  if (await confirmDiscardChanges()) done();
}

useUnsavedChanges({
  isDirty: () => modelDraftDirty.value || providerDraftDirty.value
});

function deleteModel(row) {
  return removeModel(row);
}

onMounted(() => {
  void initializeCatalog();
});
</script>

<style scoped>
.toolbar-query {
  width: 260px;
}

.toolbar-status {
  width: 120px;
}

.provider-tabs {
  margin-bottom: 12px;
}

.provider-tab-label {
  cursor: pointer;
}

.match-pattern {
  margin-left: 8px;
}

.model-card-select {
  margin-bottom: 8px;
}

.batch-action-button {
  margin-left: 8px;
}

.batch-delete-button {
  margin-left: 8px;
}

.advanced-collapse {
  margin-top: 16px;
}

.full-width {
  width: 100%;
}

.catalog-file-input {
  display: none;
}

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

.mobile-provider-filter,
.mobile-model-list {
  display: none;
}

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

  .toolbar-query {
    grid-column: 1 / -1;
    width: 100%;
  }

  .toolbar-status {
    width: 100%;
  }

  .model-catalog-page .toolbar-actions > :deep(.el-button) {
    width: 100%;
    min-height: 44px;
    margin-left: 0;
  }

  .pricing-page .toolbar-actions > :deep(.el-dropdown) {
    grid-column: 1 / -1;
    width: 100%;
  }

  .pricing-page .toolbar-actions > :deep(.el-dropdown) .el-button {
    width: 100%;
    min-height: 44px;
    margin-left: 0;
  }

  .create-model-button {
    grid-column: 1 / -1;
  }

  .catalog-import-summary > div {
    flex-direction: column;
    gap: 4px;
  }

  .catalog-import-summary dd {
    text-align: left;
  }

  .model-catalog-page .toolbar-actions > :deep(.el-input),
  .model-catalog-page .toolbar-actions > :deep(.el-select) {
    min-width: 0;
  }

  .mobile-provider-filter {
    display: grid;
    grid-template-columns: auto minmax(0, 1fr);
    align-items: center;
    gap: 12px;
    margin-bottom: 12px;
  }

  .mobile-provider-label {
    color: var(--el-text-color-regular);
    font-size: 14px;
    font-weight: 600;
  }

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

  .model-catalog-page :deep(.el-input__inner),
  .model-catalog-page :deep(.el-textarea__inner) {
    font-size: 16px;
  }
}

@media (max-width: 380px) {
  .model-card-meta,
  .model-card-pricing {
    grid-template-columns: 1fr;
  }
}

:global(.model-catalog-provider-dialog.is-fullscreen) {
  display: flex;
  flex-direction: column;
  height: 100dvh;
  margin: 0;
  overflow: hidden;
}

:global(.model-catalog-provider-dialog.is-fullscreen .el-dialog__header) {
  flex: none;
  padding: 16px;
  padding-top: max(16px, env(safe-area-inset-top));
  border-bottom: 1px solid var(--el-border-color-lighter);
}

:global(.model-catalog-provider-dialog.is-fullscreen .el-dialog__body) {
  flex: 1;
  min-height: 0;
  overflow: auto;
  overscroll-behavior: contain;
  padding: 14px 16px;
}

:global(.model-catalog-provider-dialog.is-fullscreen .el-dialog__footer) {
  flex: none;
  padding: 12px 16px;
  padding-bottom: max(12px, env(safe-area-inset-bottom));
  border-top: 1px solid var(--el-border-color-lighter);
  background: var(--el-bg-color);
}

:global(.model-catalog-provider-dialog.is-fullscreen .drawer-footer) {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px;
}

:global(.model-catalog-provider-dialog.is-fullscreen .drawer-footer .el-button) {
  width: 100%;
  min-height: 44px;
  margin-left: 0;
}

:global(.model-catalog-provider-dialog.is-fullscreen .el-input__inner) {
  font-size: 16px;
}
</style>

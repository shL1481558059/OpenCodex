<template>
  <div class="model-catalog-page">
    <ModelCatalogToolbar
      :filters="filters"
      :selected-count="selectedModels.length"
      :batch-action="batchAction"
      :catalog-exporting="catalogExporting"
      :catalog-importing="catalogImporting"
      :catalog-syncing="catalogSyncing"
      :providers-loading="providersLoading"
      :file-input-ref="bindCatalogFileInput"
      @load="loadModels" @refresh="loadAll" @export="exportCatalog" @import-command="handleCatalogImportCommand"
      @batch-enable="batchEnable" @batch-disable="batchDisable" @batch-delete="batchDelete" @clear-selection="clearSelection"
      @create-provider="openProviderDialog" @create-model="openModelDialog" @file-change="handleCatalogFileSelected"
    />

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

    <ModelCatalogImportDialog
      v-model="catalogImportVisible"
      v-model:sync-overwrite="syncOverwrite"
      :catalog-import-state="catalogImportState"
      :catalog-dialog-title="catalogDialogTitle"
      :is-mobile="isMobile"
      :catalog-import-busy="catalogImportBusy"
      :catalog-syncing="catalogSyncing"
      :catalog-exporting="catalogExporting"
      :catalog-importing="catalogImporting"
      :before-close="requestCloseCatalogImportDialog"
      @close="closeCatalogImportDialog" @begin-sync="beginSync" @export="exportCatalog" @confirm="confirmCatalogImport"
    />

    <ModelCatalogTable
      v-model:page="page" v-model:page-size="pageSize"
      :paged-models="pagedModels" :models-loading="modelsLoading" :selection="selection"
      :selected-all="selectedAll" :is-mobile="isMobile" :total="models.length"
      @select-all="toggleSelectAll" @select-model="toggleModelSelection"
      @edit="openModelDialog" @copy="copyModel" @remove="removeModel"
    />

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
import { Delete, Edit } from "@element-plus/icons-vue";
import ModelEditorForm from "../components/ModelEditorForm.vue";
import ModelCatalogToolbar from "../components/ModelCatalogToolbar.vue";
import ModelCatalogTable from "../components/ModelCatalogTable.vue";
import ModelCatalogImportDialog from "../components/ModelCatalogImportDialog.vue";
import { useMediaQuery } from "@/shared/composables/useMediaQuery";
import { confirmDiscardDraft as confirmDiscardChanges, useUnsavedChanges } from "@/shared/composables/useUnsavedChanges";
import { useModelCatalogProviders } from "../composables/useModelCatalogProviders";
import { useModelCatalogModels } from "../composables/useModelCatalogModels";
import { useModelCatalogEditor } from "../composables/useModelCatalogEditor";
import { useModelCatalogBatch } from "../composables/useModelCatalogBatch";
import { useModelCatalogImport } from "../composables/useModelCatalogImport";

const isMobile = useMediaQuery("(max-width: 767px)");

const providersApi = useModelCatalogProviders({
  onSuccess: (message) => ElMessage.success(message),
  onError: (message) => ElMessage.error(message)
});
const modelsApi = useModelCatalogModels({
  onSuccess: (message) => ElMessage.success(message),
  onError: (message) => ElMessage.error(message)
});
const batchApi = useModelCatalogBatch({
  selectedModels: modelsApi.selectedModels,
  selectedIds: () => modelsApi.selection.value.slice(),
  clearSelection: modelsApi.clearSelection,
  refreshModels: () => modelsApi.loadModels(),
  onSuccess: (message) => ElMessage.success(message),
  onWarning: (message) => ElMessage.warning(message),
  onError: (message) => ElMessage.error(message),
  confirmDelete: (count) => ElMessageBox.confirm(
    `确定删除 ${count} 个模型？删除后不可恢复。`,
    "批量删除",
    { type: "warning", confirmButtonText: "删除", cancelButtonText: "取消" }
  )
});
const editor = useModelCatalogEditor({
  providers: providersApi.providers,
  providersLoading: providersApi.providersLoading,
  providersLoadFailed: providersApi.providersLoadFailed,
  activeProvider: modelsApi.activeProvider,
  openProviderDialog: (continueToModel = false) => providersApi.openCreateDialog(continueToModel),
  refreshModels: () => modelsApi.loadModels(),
  applyServerModel: modelsApi.applyServerModel,
  onInfo: (message) => ElMessage.info(message),
  onWarning: (message) => ElMessage.warning(message),
  onError: (message) => ElMessage.error(message),
  onSuccess: (message) => ElMessage.success(message)
});
const catalogImport = useModelCatalogImport({
  onImported: () => loadAll(),
  onWarning: (message) => ElMessage.warning(message),
  onError: (message) => ElMessage.error(message),
  onInfo: (message) => ElMessage.info(message)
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

/** 原生文件输入仍归导入状态持有，同步接收挂载与卸载的 ref。 */
function bindCatalogFileInput(element) {
  catalogFileInput.value = element;
}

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

onMounted(() => {
  void initializeCatalog();
});
</script>

<style scoped>
.provider-tabs {
  margin-bottom: 12px;
}

.provider-tab-label {
  cursor: pointer;
}

.advanced-collapse {
  margin-top: 16px;
}

.full-width {
  width: 100%;
}

.mobile-provider-filter {
  display: none;
}

@media (max-width: 767px) {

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

  .model-catalog-page :deep(.el-input__inner),
  .model-catalog-page :deep(.el-textarea__inner) {
    font-size: 16px;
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

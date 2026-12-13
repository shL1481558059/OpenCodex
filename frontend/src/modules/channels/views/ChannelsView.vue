<template>
  <div class="channels-page">
    <div class="toolbar">
      <div>
        <h2>渠道配置</h2>
        <div class="text-muted">保存单个渠道后立即生效</div>
      </div>
      <div class="toolbar-actions">
        <el-button :icon="Refresh" @click="loadChannels">刷新</el-button>
        <el-popover placement="bottom-end" :width="220" trigger="click">
          <template #reference>
            <el-button :icon="Setting">列设置</el-button>
          </template>
          <div class="log-column-settings">
            <div class="log-column-settings__header">
              <span>显示列</span>
              <el-button link type="primary" @click="resetChannelColumns">恢复默认</el-button>
            </div>
            <el-checkbox-group v-model="visibleChannelColumnKeys" class="log-column-settings__list">
              <div v-for="column in availableChannelColumns" :key="column.key" class="log-column-settings__item">
                <el-checkbox :label="column.key" :value="column.key">{{ column.label }}</el-checkbox>
              </div>
            </el-checkbox-group>
          </div>
        </el-popover>
        <el-tooltip :content="bulkChannelTestDisabledReason" :disabled="!bulkChannelTestDisabledReason">
          <span>
            <el-button :icon="Connection" :disabled="Boolean(bulkChannelTestDisabledReason)" @click="openBulkChannelTest">
              批量测试
            </el-button>
          </span>
        </el-tooltip>
        <el-button :icon="Edit" :disabled="selectedChannels.length === 0" @click="openBulkChannelEdit">
          批量编辑
        </el-button>
        <el-button :icon="Download" @click="exportChannels">导出</el-button>
        <el-button :icon="Upload" @click="triggerImportChannels">导入</el-button>
        <input
          ref="importChannelsInput"
          type="file"
          accept="application/json,.json"
          style="display:none"
          @change="handleImportChannelsFile"
        />
        <el-button type="primary" :icon="Plus" @click="openChannelDrawer()">新增渠道</el-button>
      </div>
    </div>

    <el-row :gutter="12" class="channel-stats">
      <el-col :span="12" :xs="24">
        <el-statistic title="渠道总数" :value="channels.length" />
      </el-col>
      <el-col :span="12" :xs="24">
        <el-statistic title="启用渠道" :value="enabledChannelCount" />
      </el-col>
    </el-row>

    <div class="table-area">
      <el-tabs v-model="channelView" class="channel-view-tabs" @tab-change="handleChannelViewChange">
        <el-tab-pane label="原始列表" name="raw">
          <ChannelRawList
            ref="channelRawListRef"
            :channels="channels"
            :is-mobile="isMobile"
            :config-loading="configLoading"
            :is-superadmin="session.isSuperadmin"
            :is-column-visible="isColumnVisible"
            :all-mobile-channels-selected="allMobileChannelsSelected"
            :some-mobile-channels-selected="someMobileChannelsSelected"
            :selected-count="selectedChannels.length"
            :is-channel-selected="isChannelSelected"
            :channel-index-by-id="channelIndexById"
            :is-channel-toggle-saving="isChannelToggleSaving"
            :can-reset-channel-health="canResetChannelHealth"
            :reset-channel-health-loading-id="resetChannelHealthLoadingId"
            @selection-change="handleChannelSelectionChange"
            @select-all="toggleAllMobileChannels"
            @select-channel="setMobileChannelSelection"
            @toggle-enabled="toggleChannelEnabled"
            @edit="openChannelDrawer"
            @test="openChannelTest"
            @pricing="openChannelPricing"
            @copy="copyChannel"
            @reset-health="confirmResetChannelHealth"
            @delete="confirmDeleteChannel"
          />
        </el-tab-pane>

        <el-tab-pane label="归并视图" name="grouped" lazy>
          <ChannelGroupedList
            :grouped-channel-sections="groupedChannelSections"
            :channel-count="channels.length"
            :is-mobile="isMobile"
            :config-loading="configLoading"
            :all-mobile-channels-selected="allMobileChannelsSelected"
            :some-mobile-channels-selected="someMobileChannelsSelected"
            :selected-count="selectedChannels.length"
            :is-channel-selected="isChannelSelected"
            :channel-index-by-id="channelIndexById"
            :is-channel-toggle-saving="isChannelToggleSaving"
            :can-reset-channel-health="canResetChannelHealth"
            :reset-channel-health-loading-id="resetChannelHealthLoadingId"
            @selection-change="handleGroupedSelectionChange"
            @select-all="toggleAllMobileChannels"
            @select-channel="setMobileChannelSelection"
            @toggle-enabled="toggleChannelEnabled"
            @edit="openChannelDrawer"
            @test="openChannelTest"
            @pricing="openChannelPricing"
            @copy="copyChannel"
            @reset-health="confirmResetChannelHealth"
            @delete="confirmDeleteChannel"
          />
        </el-tab-pane>
      </el-tabs>
    </div>

    <!-- 渠道编辑 Drawer -->
    <ChannelEditorDrawer
      v-model="channelDrawerVisible"
      v-model:headers-text="headersText"
      :channel-draft="channelDraft"
      :compat-texts="compatTexts"
      :editing-index="editingIndex"
      :is-mobile="isMobile"
      :save-loading="saveLoading"
      :discover-loading="discoverLoading"
      :before-close="handleChannelDrawerBeforeClose"
      @type-change="handleChannelTypeChange"
      @discover="discoverModels"
      @batch-edit="openBatchEdit"
      @cancel="requestCloseChannelDrawer"
      @save="saveChannel"
    />

    <ChannelDiscoverModelsDialog
      ref="discoverDialogRef"
      v-model="discoverModelsVisible"
      :rows="discoveredModelRows"
      :is-mobile="isMobile"
      :selected-count="selectedDiscoveredModels.length"
      :is-selected="isDiscoveredModelSelected"
      @selection-change="handleDiscoveredModelSelectionChange"
      @select-model="setDiscoveredModelSelection"
      @add="addSelectedModels"
    />

    <ChannelModelMappingDialog
      v-model="batchEditVisible"
      v-model:text="batchEditText"
      :is-mobile="isMobile"
      :before-close="handleBatchEditBeforeClose"
      @cancel="requestCloseBatchEdit"
      @apply="applyBatchEdit"
    />

    <ChannelPricingDialog
      v-model="channelPricingVisible"
      :title="channelPricingTitle"
      :is-mobile="isMobile"
      :channel-pricing-rows="channelPricingRows"
      :channel-pricing-loading="channelPricingLoading"
      :channel-pricing-restoring-id="channelPricingRestoringId"
      @edit="openChannelPricingEditor"
      @restore="restoreChannelPricing"
      @refresh="loadChannelPricingRows"
    />

    <ChannelPricingEditorDialog
      v-model="channelPricingEditorVisible"
      v-model:catalog-text="channelPricingCatalogText"
      :title="channelPricingEditorTitle"
      :is-mobile="isMobile"
      :draft="channelPricingDraft"
      :providers="modelProviders"
      :saving="channelPricingSaving"
      :before-close="handleChannelPricingEditorBeforeClose"
      @cancel="requestCloseChannelPricingEditor"
      @save="saveChannelPricing"
    />

    <ChannelBulkEditDialog
      v-model="bulkEditVisible"
      :is-mobile="isMobile"
      :selected-count="selectedChannels.length"
      :selected-channels-contain-images="selectedChannelsContainImages"
      :bulk-edit-fields="bulkEditFields"
      :bulk-edit-draft="bulkEditDraft"
      :bulk-edit-saving="bulkEditSaving"
      :before-close="handleBulkEditBeforeClose"
      @cancel="requestCloseBulkEdit"
      @apply="applyBulkChannelEdit"
    />

    <!-- 批量测试 Dialog -->
    <ChannelBulkTestDialog
      v-model="bulkTestVisible"
      :is-mobile="isMobile"
      :form="bulkTestForm"
      :bulk-test-rows="bulkTestRows"
      :bulk-test-running="bulkTestRunning"
      :bulk-test-summary="bulkTestSummary"
      :bulk-test-run-button-text="bulkTestRunButtonText"
      :before-close="handleBulkTestBeforeClose"
      @form-change="Object.assign(bulkTestForm, $event)"
      @row-model-change="(row, model) => { row.model = model; }"
      @run="bulkDiagnostics.run"
      @cancel="bulkDiagnostics.cancel"
      @close="bulkDiagnostics.close"
    />

    <!-- 渠道测试 Dialog -->
    <ChannelTestDialog
      v-model="channelTestVisible"
      :title="channelTestTitle"
      :is-mobile="isMobile"
      :testing-channel="testingChannel"
      :form="channelTestForm"
      :model-options="channelTestModelOptions"
      :test-result="testResult"
      :test-loading="testLoading"
      @model-change="channelTestForm.model = $event"
      @prompt-change="channelTestForm.prompt = $event"
      @test="testChannel"
      @close="closeChannelTest"
      @closed="handleChannelTestClosed"
    />
  </div>
</template>

<script setup lang="ts">
import "../styles/channelDialogs.css";
import ChannelRawList from "../components/ChannelRawList.vue";
import ChannelGroupedList from "../components/ChannelGroupedList.vue";
import ChannelTestDialog from "../components/ChannelTestDialog.vue";
import ChannelBulkTestDialog from "../components/ChannelBulkTestDialog.vue";
import ChannelEditorDrawer from "../components/ChannelEditorDrawer.vue";
import ChannelPricingDialog from "../components/ChannelPricingDialog.vue";
import ChannelPricingEditorDialog from "../components/ChannelPricingEditorDialog.vue";
import ChannelDiscoverModelsDialog from "../components/ChannelDiscoverModelsDialog.vue";
import ChannelModelMappingDialog from "../components/ChannelModelMappingDialog.vue";
import ChannelBulkEditDialog from "../components/ChannelBulkEditDialog.vue";
import { ref, reactive, computed, watch, nextTick, onMounted, onBeforeUnmount } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { ElMessageBox } from "element-plus/es/components/message-box/index.mjs";
import { useSessionStore } from "@/modules/auth/stores/session";
import { useMediaQuery } from "@/shared/composables/useMediaQuery";
import {
  bindDirtyBeforeClose,
  confirmDiscardDraft as confirmDiscardChanges,
  useUnsavedChanges,
} from "@/shared/composables/useUnsavedChanges";
import {
  Connection,
  Download,
  Edit,
  Plus,
  Refresh,
  Setting,
  Upload,
} from "@element-plus/icons-vue";
import {
  canUseChatStreamTest,
  isImagesChannel
} from "../state/channelImagesState.js";
import {
  normalizeModels,
} from "../state/channelValues";
import { buildGroupedChannelSections } from "../state/channelGrouping";
import { buildChannelTestRequest } from "../state/channelDiagnostics";
import {
  type Channel,
  type ChannelModelInfoItem,
} from "../api/channels";
import { useChannelList } from "../composables/useChannelList";
import { useChannelEditor } from "../composables/useChannelEditor";
import { useChannelModelDiscovery } from "../composables/useChannelModelDiscovery";
import { useChannelModelMapping } from "../composables/useChannelModelMapping";
import { useChannelColumns } from "../composables/useChannelColumns";
import { useChannelSelection } from "../composables/useChannelSelection";
import { useChannelRuntime } from "../composables/useChannelRuntime";
import {
  useChannelBulkDiagnostics,
  useChannelDiagnostics
} from "../composables/useChannelDiagnostics";
import { useChannelPricing } from "../composables/useChannelPricing";

const session = useSessionStore();

// --- 渠道列表：加载 / 保存 / 启停 / 排序 / 导入导出 / 批量编辑 ---
const channelList = useChannelList({ onChannelsChanged: () => reconcileSelectedChannels() });
const channels = channelList.channels;
const configLoading = channelList.loading;
const saveLoading = channelList.saveLoading;
const bulkEditVisible = channelList.bulkEditVisible;
const bulkEditSaving = channelList.bulkEditSaving;
const bulkEditFields = channelList.bulkEditFields;
const bulkEditDraft = channelList.bulkEditDraft;
const resetChannelHealthLoadingId = channelList.resetHealthLoadingId;
const importChannelsInput = channelList.importInput;

// --- 渠道运行时 SSE（列表返回后才启动；离开页面即停止）---
const channelRuntime = useChannelRuntime({
  onPayload: (payload) => channelList.applyRuntimePayload(payload)
});

// --- 单项诊断（AbortController + 代次守卫；关闭弹窗/切换对象/卸载时取消）---
const singleDiagnostics = useChannelDiagnostics();
const testResult = singleDiagnostics.result;
const testLoading = singleDiagnostics.loading;
const channelTestVisible = ref(false);
const testingChannel = ref<Channel | null>(null);
const channelTestForm = reactive({ model: "", prompt: "你好" });

// --- 批量诊断（并发 worker + 取消）---
const bulkDiagnostics = useChannelBulkDiagnostics();
const bulkTestVisible = bulkDiagnostics.visible;
const bulkTestRunning = bulkDiagnostics.running;
const bulkTestRows = bulkDiagnostics.rows;
const bulkTestForm = bulkDiagnostics.form;
const bulkTestSummary = bulkDiagnostics.summary;
const bulkTestRunButtonText = bulkDiagnostics.runButtonText;

// --- 渠道模型定价编辑 ---
const pricing = useChannelPricing();
const channelPricingVisible = pricing.visible;
const channelPricingEditorVisible = pricing.editorVisible;
const channelPricingLoading = pricing.loading;
const channelPricingSaving = pricing.saving;
const channelPricingRestoringId = pricing.restoringId;
const channelPricingRows = pricing.rows;
const channelPricingChannel = pricing.channel;
const channelPricingCatalogText = pricing.catalogText;
const channelPricingDraft = pricing.draft;
const modelProviders = pricing.providers;
const channelPricingEditorDirty = pricing.editorDirty;

// --- 渠道编辑抽屉草稿 ---
const editor = useChannelEditor({ channels, persist: channelList.saveChannel });
const {
  visible: channelDrawerVisible,
  editingIndex,
  draft: channelDraft,
  headersText,
  compatTexts,
  dirty: channelEditorDirty,
  open: openChannelDrawer,
  requestClose: requestCloseChannelDrawer,
  beforeClose: handleChannelDrawerBeforeClose,
  handleTypeChange: handleChannelTypeChange,
  copy: copyChannel
} = editor;

const channelRawListRef = ref<InstanceType<typeof ChannelRawList> | null>(null);
const channelTableRef = computed(() => channelRawListRef.value?.tableRef);
const {
  selectedChannels,
  allMobileChannelsSelected,
  someMobileChannelsSelected,
  handleChannelSelectionChange,
  reconcileSelectedChannels,
  isChannelSelected,
  setMobileChannelSelection,
  toggleAllMobileChannels,
  handleGroupedSelectionChange
} = useChannelSelection(channels);
const channelView = ref("raw");

const discoverDialogRef = ref<InstanceType<typeof ChannelDiscoverModelsDialog> | null>(null);
const discoveredModelsTableRef = computed(() => discoverDialogRef.value?.tableRef);
const discovery = useChannelModelDiscovery({
  draft: channelDraft,
  compatTexts,
  headersText,
  table: discoveredModelsTableRef,
  onEmpty: () => ElMessage.info("未发现模型"),
  onError: error => ElMessage.error((error as Error).message),
  onAdded: count => ElMessage.success(`已添加 ${count} 个模型`)
});
const {
  loading: discoverLoading,
  visible: discoverModelsVisible,
  rows: discoveredModelRows,
  selected: selectedDiscoveredModels,
  discover: discoverModels,
  addSelected: addSelectedModels,
  handleSelectionChange: handleDiscoveredModelSelectionChange,
  isSelected: isDiscoveredModelSelected,
  setSelection: setDiscoveredModelSelection
} = discovery;

const modelMapping = useChannelModelMapping({
  draft: channelDraft,
  onInvalidLine: line => ElMessage.warning(`格式错误（缺少逗号），已跳过：${line}`)
});
const {
  visible: batchEditVisible,
  text: batchEditText,
  dirty: batchEditDirty,
  open: openBatchEdit,
  requestClose: requestCloseBatchEdit,
  beforeClose: handleBatchEditBeforeClose
} = modelMapping;

// 路由离开保护：抽屉 / 批量编辑 / 模型映射文本 / 定价编辑器任一有草稿即拦截。
const channelPageDirty = computed(
  () =>
    channelEditorDirty.value ||
    channelList.bulkEditDirty.value ||
    batchEditDirty.value ||
    channelPricingEditorDirty.value
);
useUnsavedChanges({ isDirty: () => channelPageDirty.value });

const isMobile = useMediaQuery("(max-width: 767px)");
const isSmallDesktop = useMediaQuery("(max-width: 1200px)");

// 离开移动端布局时把已选渠道恢复到桌面表格（与迁移前行为一致）。
watch(isMobile, (next, previous) => {
  if (previous && !next) {
    restoreDesktopSelections();
  }
});

watch(channelPricingVisible, (visible) => {
  if (!visible) {
    pricing.close();
  }
});

// --- 渠道列表自定义列 ---
const {
  visibleChannelColumnKeys,
  availableChannelColumns,
  isColumnVisible,
  resetChannelColumns
} = useChannelColumns({
  isSuperadmin: computed(() => session.isSuperadmin),
  isSmallDesktop
});

const enabledChannelCount = computed(() => channels.value.filter((c) => c.enabled !== false).length);
const selectedChannelsContainImages = computed(() => selectedChannels.value.some(isImagesChannel));
const bulkChannelTestDisabledReason = computed(() => {
  if (selectedChannels.value.length === 0) return "请先选择渠道";
  return selectedChannels.value.some(isImagesChannel)
    ? "图片渠道使用 generation / edit 非流式接口，不能使用聊天流批量测试"
    : "";
});
const groupedChannelSections = computed(() => buildGroupedChannelSections(channels.value));
const channelTestModelOptions = computed(() => normalizeModels(testingChannel.value?.models).map((item) => item.model));
const channelTestTitle = computed(() => {
  const name = testingChannel.value?.name || testingChannel.value?.id || "";
  return name ? `测试连接 - ${name}` : "测试连接";
});
const channelPricingTitle = computed(() => {
  const channel = channelPricingChannel.value;
  return channel ? `模型信息 - ${channel.name || channel.id}` : "模型信息";
});
const channelPricingEditorTitle = computed(() => {
  const model = channelPricingDraft.request_model || "";
  return model ? `编辑模型信息 - ${model}` : "编辑模型信息";
});

async function loadChannels() {
  try {
    await channelList.loadChannels();
    selectedChannels.value = [];
    await nextTick();
    channelTableRef.value?.clearSelection();
  } catch (error) {
    ElMessage.error((error as Error).message);
  }
}

async function restoreDesktopSelections() {
  const selectedIds = new Set(selectedChannels.value.map((channel) => channel.id));
  const selectedModels = new Set(selectedDiscoveredModels.value);

  if (channelView.value !== "raw") {
    selectedChannels.value = [];
  }

  await nextTick();

  if (channelView.value === "raw" && channelTableRef.value) {
    channelTableRef.value.clearSelection();
    for (const channel of channels.value) {
      if (selectedIds.has(channel.id)) {
        channelTableRef.value.toggleRowSelection(channel, true);
      }
    }
  }

  if (discoverModelsVisible.value && discoveredModelsTableRef.value) {
    discoveredModelsTableRef.value.clearSelection();
    for (const row of discoveredModelRows.value) {
      if (!row.exists && selectedModels.has(row.model)) {
        discoveredModelsTableRef.value.toggleRowSelection(row, true);
      }
    }
  }
}

async function handleChannelViewChange() {
  selectedChannels.value = [];
  await nextTick();
  channelTableRef.value?.clearSelection();
}

async function saveChannel() {
  const validationError = editor.validate();
  if (validationError) {
    ElMessage.warning(validationError);
    return;
  }

  try {
    await editor.save();
    ElMessage.success("渠道配置已保存并生效");
    await loadChannels();
  } catch (error) {
    ElMessage.error((error as Error).message);
  }
}

// --- 删除 / 启停 / 重置健康状态 ---

function channelIndexById(channelId: string) {
  return channels.value.findIndex((channel) => channel.id === channelId);
}

function isChannelToggleSaving(channel: Channel, index: number) {
  return channelList.isToggleSaving(channel, index);
}

async function toggleChannelEnabled(channel: Channel, index: number, enabled: string | number | boolean) {
  try {
    const nextEnabled = await channelList.toggleChannelEnabled(channel, index, enabled);
    ElMessage.success(nextEnabled ? "渠道已启用" : "渠道已停用");
  } catch (error) {
    ElMessage.error((error as Error).message);
  }
}

async function confirmDeleteChannel(channel: Channel) {
  try {
    await ElMessageBox.confirm(
      `确定删除渠道“${channel?.name || channel?.id}”？`,
      "删除渠道",
      {
        type: "warning",
        confirmButtonText: "删除",
        cancelButtonText: "取消"
      }
    );
  } catch {
    return;
  }
  await deleteChannelById(channel.id);
}

async function deleteChannelById(channelId: string) {
  try {
    await channelList.deleteChannelById(channelId);
    selectedChannels.value = selectedChannels.value.filter((item) => item.id !== channelId);
    await loadChannels();
    ElMessage.success("渠道已删除");
  } catch (error) {
    ElMessage.error((error as Error).message);
  }
}

function canResetChannelHealth(channel: Channel | null) {
  return channel?.health_status === "open" || channel?.health_status === "half_open";
}

async function confirmResetChannelHealth(channel: Channel) {
  if (!canResetChannelHealth(channel) || !channel?.id) {
    return;
  }

  try {
    await ElMessageBox.confirm(
      `确认重置渠道“${channel.name || channel.id}”的可用状态吗？`,
      "重置可用状态",
      {
        type: "warning",
        confirmButtonText: "重置",
        cancelButtonText: "取消"
      }
    );
  } catch {
    return;
  }

  try {
    await channelList.resetChannelHealthById(channel.id);
    ElMessage.success("已重置渠道可用状态");
    await loadChannels();
  } catch (error) {
    ElMessage.error((error as Error).message);
  }
}

// --- 导入 / 导出 ---

function exportChannels() {
  channelList.exportChannels();
  ElMessage.success("渠道配置已导出");
}

function triggerImportChannels() {
  channelList.triggerImport();
}

async function handleImportChannelsFile(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) return;
  input.value = "";
  try {
    await channelList.importChannelsFromFile(file);
    ElMessage.success("渠道配置导入成功");
    await loadChannels();
  } catch (error) {
    ElMessage.error((error as Error).message || "导入失败");
  }
}

// --- 批量编辑 ---

function openBulkChannelEdit() {
  if (selectedChannels.value.length === 0) {
    ElMessage.warning("请先选择渠道");
    return;
  }

  channelList.openBulkEdit(selectedChannels.value);
}

function closeBulkEdit() {
  channelList.resetBulkEdit();
  bulkEditVisible.value = false;
}

/** 批量编辑弹窗关闭确认：勾选了字段才算脏，取消则保持打开。 */
async function requestCloseBulkEdit() {
  if (channelList.bulkEditDirty.value && !(await confirmDiscardChanges())) {
    return;
  }
  closeBulkEdit();
}

const handleBulkEditBeforeClose = bindDirtyBeforeClose(
  () => channelList.bulkEditDirty.value, closeBulkEdit,
);

async function applyBulkChannelEdit() {
  try {
    const updatedCount = await channelList.applyBulkChannelEdit(selectedChannels.value);
    selectedChannels.value = [];
    await nextTick();
    channelTableRef.value?.clearSelection();
    closeBulkEdit();
    await loadChannels();
    ElMessage.success(`已更新 ${updatedCount} 个渠道`);
  } catch (error) {
    ElMessage.error((error as Error).message);
  }
}

// --- 单项诊断 ---

function openChannelTest(channel: Channel | null) {
  if (!canUseChatStreamTest(channel)) {
    ElMessage.warning("图片渠道使用 generation / edit 非流式接口，不能使用聊天流测试");
    return;
  }
  if (!channel?.id) {
    ElMessage.warning("请先保存渠道后再测试连接");
    return;
  }
  // 切换测试对象：取消上一对象的在途请求，清空旧结果。
  singleDiagnostics.reset();
  testingChannel.value = channel;
  channelTestForm.model = normalizeModels(channel.models)[0]?.model || "";
  channelTestForm.prompt = "你好";
  channelTestVisible.value = true;
}

async function testChannel() {
  const channel = testingChannel.value;
  if (!channel?.id) {
    ElMessage.warning("请先保存渠道后再测试连接");
    return;
  }
  const payload = buildChannelTestRequest(
    channel.id,
    channelTestForm.model || normalizeModels(channel.models)[0]?.model || "",
    channelTestForm.prompt || "你好",
    256
  );
  await singleDiagnostics.run(payload);
}

function closeChannelTest() {
  singleDiagnostics.cancel();
  channelTestVisible.value = false;
}

function handleChannelTestClosed() {
  // 关闭弹窗（按钮 / 点击遮罩 / ESC）时取消在途诊断请求。
  singleDiagnostics.cancel();
  channelTestVisible.value = false;
}

// --- 批量诊断 ---

function openBulkChannelTest() {
  if (selectedChannels.value.some(isImagesChannel)) {
    ElMessage.warning("所选渠道包含图片渠道，不能使用聊天流批量测试");
    return;
  }
  if (selectedChannels.value.length === 0) {
    ElMessage.warning("请先选择渠道");
    return;
  }

  bulkDiagnostics.open(selectedChannels.value);
}

function handleBulkTestBeforeClose(done: () => void) {
  if (bulkTestRunning.value) {
    bulkDiagnostics.cancel();
  }
  done();
}

// --- 模型发现 ---

// --- 批量编辑模型映射 ---

function applyBatchEdit() {
  const count = modelMapping.apply();
  ElMessage.success(`已更新 ${count} 条模型映射`);
}

// --- 渠道模型定价编辑 ---

async function openChannelPricing(channel: Channel | null) {
  if (!channel?.id) {
    ElMessage.error("渠道 ID 不能为空");
    return;
  }

  try {
    await pricing.open(channel);
  } catch (error) {
    ElMessage.error((error as Error).message);
  }
}

async function loadChannelPricingRows() {
  try {
    await pricing.loadRows();
  } catch (error) {
    channelPricingRows.value = [];
    ElMessage.error((error as Error).message);
  }
}

function openChannelPricingEditor(row: ChannelModelInfoItem) {
  pricing.openEditor(row);
}

function closeChannelPricingEditor() {
  pricing.closeEditor();
}

/** 定价编辑器关闭确认：草稿/Catalog 文本相对打开时快照变化才算脏。 */
async function requestCloseChannelPricingEditor() {
  if (channelPricingEditorDirty.value && !(await confirmDiscardChanges())) {
    return;
  }
  closeChannelPricingEditor();
}

const handleChannelPricingEditorBeforeClose = bindDirtyBeforeClose(
  () => channelPricingEditorDirty.value, closeChannelPricingEditor,
);

async function saveChannelPricing() {
  try {
    await pricing.save();
    ElMessage.success("渠道模型信息已保存");
  } catch (error) {
    ElMessage.error((error as Error).message);
  }
}

async function restoreChannelPricing(row: ChannelModelInfoItem) {
  if (!channelPricingChannel.value?.id || !row?.override_model?.id) {
    return;
  }

  try {
    await pricing.restore(row);
    ElMessage.success("已恢复全局模型信息");
  } catch (error) {
    ElMessage.error((error as Error).message);
  }
}

// 列表加载结束后启动运行时流，沿原页面作用域管理释放。
onMounted(() => {
  void channelRuntime.startAfter(loadChannels());
});

onBeforeUnmount(() => {
  channelRuntime.stop();
  channelList.dispose();
  discovery.dispose();
});
</script>

<style scoped>
.channel-view-tabs {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.channel-view-tabs :deep(.el-tabs__content) {
  flex: 1;
  min-height: 0;
  overflow: hidden;
}

.channel-view-tabs :deep(.el-tab-pane) {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

@media (max-width: 900px) {
  .channel-view-tabs,
  .channel-view-tabs :deep(.el-tabs__content),
  .channel-view-tabs :deep(.el-tab-pane) {
    flex: none;
    min-height: 0;
  }
}

@media (max-width: 767px) {
  .channels-page {
    min-width: 0;
  }

  .channels-page .toolbar {
    margin-bottom: 14px;
  }

  .channels-page .toolbar-actions {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
    width: 100%;
    padding-top: 12px;
  }

  .channel-stats {
    row-gap: 12px;
  }

  .channels-page .toolbar-actions > *,
  .channels-page .toolbar-actions > :deep(.el-button),
  .channels-page .toolbar-actions > :deep(.el-tooltip__trigger),
  .channels-page .toolbar-actions > span > :deep(.el-button) {
    width: 100%;
    margin: 0;
  }

  .channels-page :deep(.el-button) {
    min-height: 44px;
  }

  .channels-page :deep(.el-input__inner),
  .channels-page :deep(.el-textarea__inner) {
    font-size: 16px;
  }

  .channel-view-tabs :deep(.el-tabs__header) {
    margin-bottom: 12px;
  }
}
</style>

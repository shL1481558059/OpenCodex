<template>
  <div class="web-search-page">
    <div class="toolbar">
      <div>
        <h2>Web Search</h2>
        <div class="text-muted">配置 web_search 工具的代理处理方式</div>
      </div>
      <div class="toolbar-actions">
        <el-button :icon="Refresh" :loading="webSearchLoading" :disabled="webSearchSaving" @click="loadWebSearch">刷新</el-button>
        <el-button :icon="Download" :loading="webSearchExporting" :disabled="webSearchSaving" @click="exportWebSearch">导出</el-button>
        <el-button :icon="Upload" :disabled="webSearchSaving" @click="triggerImportWebSearch">导入</el-button>
        <input
          ref="importWebSearchInput"
          type="file"
          accept="application/json,.json"
          style="display:none"
          @change="handleImportWebSearchFile"
        />
        <el-button :icon="Plus" :disabled="webSearchSaving" @click="openWebSearchKeyDrawer()">新增 Web Search Key</el-button>
      </div>
    </div>

    <el-row class="web-search-stats" :gutter="12">
      <el-col :span="8" :xs="8">
        <el-statistic
          title="当前模式"
          :value="0"
          :formatter="formatWebSearchModeStatistic"
        />
      </el-col>
      <el-col :span="8" :xs="8">
        <el-statistic title="可用 Key" :value="webSearchEnabledKeyCount" />
      </el-col>
      <el-col :span="8" :xs="8">
        <el-statistic title="累计调用" :value="webSearchTotalUsage" />
      </el-col>
    </el-row>

    <div class="web-search-control-row">
      <span>处理方式</span>
      <el-segmented
        :model-value="webSearchModeDraft"
        :options="webSearchModeOptions"
        :disabled="webSearchLoading || webSearchSaving"
        @change="handleWebSearchModeChange"
      />
      <span>严格模式</span>
      <el-switch
        :model-value="webSearchStrictDraft"
        :disabled="webSearchLoading || webSearchSaving"
        @change="handleWebSearchStrictChange"
      />
      <span class="text-muted web-search-strict-hint">设置模拟注入的 web_search 工具的 strict</span>
    </div>

    <div class="section-scroll">
      <el-table
        v-loading="webSearchLoading"
        class="desktop-web-search-list"
        :data="webSearchConfig.keys"
        row-key="client_id"
        style="width: 100%; margin-top: 16px"
        empty-text="暂无 Web Search Key"
      >
        <el-table-column label="#" width="64">
          <template #default="{ $index }">{{ $index + 1 }}</template>
        </el-table-column>
        <el-table-column label="服务商" width="120">
          <template #default="{ row }">
            {{ formatWebSearchProvider(row.provider) }}
          </template>
        </el-table-column>
        <el-table-column label="API Key" min-width="240">
          <template #default="{ row }">
            <span class="masked-key">{{ maskWebSearchKey(row.key) }}</span>
          </template>
        </el-table-column>
        <el-table-column label="调用次数" width="160">
          <template #default="{ row }">
            {{ Number(row.usage_count || 0) }} / {{ webSearchKeyLimit(row) }}
          </template>
        </el-table-column>
        <el-table-column label="单 Key 上限" width="130">
          <template #default="{ row }">
            {{ webSearchKeyLimit(row) }}
          </template>
        </el-table-column>
        <el-table-column label="状态" width="100">
          <template #default="{ row }">
            <el-tag :type="row.enabled === false ? 'warning' : 'success'">
              {{ row.enabled === false ? "停用" : "启用" }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="240" align="center">
          <template #default="{ row, $index }">
            <div class="inline-actions channel-table-actions">
              <el-button
                size="small"
                type="primary"
                plain
                :loading="row.id && webSearchTestingId === row.id"
                :disabled="webSearchSaving"
                @click="testWebSearchKey(row)"
              >
                测试
              </el-button>
              <el-button size="small" :icon="Edit" :disabled="webSearchSaving" @click="openWebSearchKeyDrawer(row, $index)">编辑</el-button>
              <el-popconfirm title="删除这个 Web Search Key？" @confirm="deleteWebSearchKey($index)">
                <template #reference>
                  <el-button size="small" type="danger" :icon="Delete" :disabled="webSearchSaving">删除</el-button>
                </template>
              </el-popconfirm>
            </div>
          </template>
        </el-table-column>
      </el-table>

      <div v-loading="webSearchLoading" class="mobile-card-list mobile-web-search-list">
        <el-empty
          v-if="!webSearchLoading && webSearchConfig.keys.length === 0"
          description="暂无 Web Search Key"
          :image-size="64"
        />
        <article
          v-for="(row, index) in webSearchConfig.keys"
          :key="row.client_id"
          class="mobile-data-card"
        >
          <header class="mobile-data-card__header">
            <div class="mobile-data-card__heading">
              <span class="mobile-data-card__index">#{{ index + 1 }}</span>
              <strong class="mobile-data-card__title">{{ formatWebSearchProvider(row.provider) }}</strong>
            </div>
            <el-tag :type="row.enabled === false ? 'warning' : 'success'">
              {{ row.enabled === false ? "停用" : "启用" }}
            </el-tag>
          </header>

          <dl class="mobile-data-card__details">
            <div>
              <dt>API Key</dt>
              <dd><code class="mobile-key-value">{{ maskWebSearchKey(row.key) }}</code></dd>
            </div>
            <div>
              <dt>调用次数</dt>
              <dd>{{ Number(row.usage_count || 0) }} / {{ webSearchKeyLimit(row) }}</dd>
            </div>
            <div>
              <dt>单 Key 上限</dt>
              <dd>{{ webSearchKeyLimit(row) }}</dd>
            </div>
          </dl>

          <div class="mobile-card-actions">
            <el-button
              type="primary"
              plain
              :loading="row.id && webSearchTestingId === row.id"
              :disabled="webSearchSaving"
              @click="testWebSearchKey(row)"
            >
              测试
            </el-button>
            <el-button
              :icon="Edit"
              :disabled="webSearchSaving"
              @click="openWebSearchKeyDrawer(row, index)"
            >
              编辑
            </el-button>
            <el-popconfirm title="删除这个 Web Search Key？" @confirm="deleteWebSearchKey(index)">
              <template #reference>
                <el-button type="danger" :icon="Delete" :disabled="webSearchSaving">删除</el-button>
              </template>
            </el-popconfirm>
          </div>
        </article>
      </div>

      <el-alert
        v-if="webSearchTestResult"
        class="channel-test-result"
        :title="webSearchTestResult.ok ? 'Web Search Key 测试成功' : 'Web Search Key 测试失败'"
        :type="webSearchTestResult.ok ? 'success' : 'error'"
        show-icon
        :closable="false"
      >
        <div class="channel-test-result__meta">
          <span>耗时 {{ displayMs(webSearchTestResult.duration_ms) }}</span>
          <span v-if="webSearchTestResult.key">调用 {{ webSearchTestResult.key.usage_count }} / {{ webSearchTestResult.key.usage_limit || webSearchTestResult.key.key_usage_limit || webSearchConfig.default_key_usage_limit }}</span>
        </div>
        <div class="channel-test-output">{{ formatWebSearchTestResult(webSearchTestResult) }}</div>
      </el-alert>
    </div>

    <!-- Web Search Key 编辑 Drawer -->
    <el-drawer
      v-model="webSearchKeyDrawerVisible"
      class="web-search-key-drawer"
      :title="webSearchKeyEditingIndex === -1 ? '新增 Web Search Key' : '编辑 Web Search Key'"
      size="520px"
      :before-close="handleWebSearchKeyDrawerBeforeClose"
    >
      <el-form label-position="top" :model="webSearchKeyDraft">
        <el-form-item label="服务商">
          <el-select v-model="webSearchKeyDraft.provider" class="full-width">
            <el-option
              v-for="provider in webSearchProviderOptions"
              :key="provider.value"
              :label="provider.label"
              :value="provider.value"
            />
          </el-select>
        </el-form-item>
        <el-form-item label="API Key">
          <el-input
            v-model="webSearchKeyDraft.key"
            type="password"
            show-password
            placeholder="请输入 Web Search API Key"
            autocomplete="off"
          />
        </el-form-item>
        <el-form-item label="启用">
          <el-switch v-model="webSearchKeyDraft.enabled" />
        </el-form-item>
        <el-form-item label="已用次数">
          <el-input-number
            v-model="webSearchKeyDraft.usage_count"
            class="full-width"
            :min="0"
            :step="1"
            :precision="0"
            controls-position="right"
          />
        </el-form-item>
        <el-form-item label="单 Key 上限">
          <el-input-number
            v-model="webSearchKeyDraft.usage_limit"
            class="full-width"
            :min="1"
            :step="100"
            :precision="0"
            controls-position="right"
          />
        </el-form-item>
        <el-alert type="info" :closable="false" title="点击“应用”后立即生效。" />
      </el-form>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="requestCloseWebSearchKeyDrawer">取消</el-button>
          <el-button type="primary" :loading="webSearchSaving" @click="applyWebSearchKeyDraft">
            应用
          </el-button>
        </div>
      </template>
    </el-drawer>
  </div>
</template>

<script setup>
import { onMounted, ref } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { ElMessageBox } from "element-plus/es/components/message-box/index.mjs";
import { Delete, Download, Edit, Plus, Refresh, Upload } from "@element-plus/icons-vue";
import { useUnsavedChanges } from "@/shared/composables/useUnsavedChanges";
import { useWebSearchConfig } from "../composables/useWebSearchConfig";
import {
  displayMs,
  formatWebSearchMode,
  formatWebSearchProvider,
  formatWebSearchTestResult,
  maskWebSearchKey,
  webSearchKeyUsageLimit,
} from "../state/webSearchState";

// 过渡期约定：路由仍传入 api prop，页面已改为直接 import 领域 API；
// 该声明由集成阶段统一移除（见 ARCHITECTURE.md 第 10 节）。
const webSearchModeOptions = [
  { label: "模拟", value: "simulate" },
  { label: "转换", value: "convert" },
  { label: "关闭", value: "disabled" },
];

const {
  config: webSearchConfig,
  loading: webSearchLoading,
  saving: webSearchSaving,
  exporting: webSearchExporting,
  testingId: webSearchTestingId,
  testResult: webSearchTestResult,
  modeDraft: webSearchModeDraft,
  strictDraft: webSearchStrictDraft,
  providerOptions: webSearchProviderOptions,
  enabledKeyCount: webSearchEnabledKeyCount,
  totalUsage: webSearchTotalUsage,
  keyDrawerVisible: webSearchKeyDrawerVisible,
  keyEditingIndex: webSearchKeyEditingIndex,
  keyDraft: webSearchKeyDraft,
  keyDraftDirty: webSearchKeyDraftDirty,
  load: loadWebSearch,
  exportConfig: exportWebSearch,
  importFile: importWebSearchFile,
  openKeyDrawer: openWebSearchKeyDrawer,
  closeKeyDrawer: closeWebSearchKeyDrawer,
  applyKeyDraft: applyWebSearchKeyDraft,
  deleteKey: deleteWebSearchKey,
  testKey: testWebSearchKey,
  handleModeChange: handleWebSearchModeChange,
  handleStrictChange: handleWebSearchStrictChange,
} = useWebSearchConfig({
  notifier: {
    success: (message) => ElMessage.success(message),
    error: (message) => ElMessage.error(message),
  },
});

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

async function requestCloseWebSearchKeyDrawer() {
  if (!webSearchKeyDraftDirty.value) {
    closeWebSearchKeyDrawer();
    return;
  }
  if (await confirmDiscardChanges()) closeWebSearchKeyDrawer();
}

async function handleWebSearchKeyDrawerBeforeClose(done) {
  if (!webSearchKeyDraftDirty.value) {
    done();
    closeWebSearchKeyDrawer();
    return;
  }
  if (await confirmDiscardChanges()) {
    done();
    closeWebSearchKeyDrawer();
  }
}

useUnsavedChanges({ isDirty: () => webSearchKeyDraftDirty.value });

const importWebSearchInput = ref(null);

function triggerImportWebSearch() {
  importWebSearchInput.value?.click();
}

async function handleImportWebSearchFile(event) {
  const file = event.target.files?.[0];
  if (!file) return;
  event.target.value = "";
  await importWebSearchFile(file);
}

function webSearchKeyLimit(key) {
  return webSearchKeyUsageLimit(key, webSearchConfig.default_key_usage_limit);
}

function formatWebSearchModeStatistic() {
  return formatWebSearchMode(webSearchConfig.mode);
}

onMounted(() => {
  loadWebSearch();
});
</script>

<style scoped>
.mobile-web-search-list {
  display: none;
}

@media (max-width: 600px) {
  .desktop-web-search-list {
    display: none;
  }

  .mobile-web-search-list {
    display: grid;
  }

  .web-search-stats {
    row-gap: 8px;
  }

  .web-search-stats :deep(.el-col) {
    min-width: 0;
  }

  .web-search-stats :deep(.el-statistic) {
    min-height: 78px;
    padding: 10px 8px;
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
  }

  .web-search-stats :deep(.el-statistic__head) {
    margin-bottom: 6px;
    font-size: 12px;
  }

  .web-search-stats :deep(.el-statistic__content) {
    font-size: 20px;
    overflow-wrap: anywhere;
  }

  .web-search-control-row {
    gap: 8px;
    margin-top: 16px;
  }

  .web-search-control-row :deep(.el-segmented) {
    width: 100%;
  }

  .web-search-control-row :deep(.el-segmented__item) {
    flex: 1;
    min-height: 44px;
  }

  .mobile-card-list {
    position: relative;
    gap: 12px;
    min-height: 96px;
    margin-top: 16px;
  }

  .mobile-data-card {
    min-width: 0;
    padding: 14px;
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
    background: var(--el-bg-color);
  }

  .mobile-data-card__header,
  .mobile-data-card__heading {
    display: flex;
    align-items: flex-start;
    gap: 8px;
  }

  .mobile-data-card__header {
    justify-content: space-between;
  }

  .mobile-data-card__heading {
    min-width: 0;
  }

  .mobile-data-card__index {
    flex: 0 0 auto;
    color: var(--el-text-color-secondary);
    font-size: 12px;
    line-height: 1.8;
  }

  .mobile-data-card__title {
    min-width: 0;
    font-size: 15px;
    line-height: 1.45;
    overflow-wrap: anywhere;
  }

  .mobile-data-card__header :deep(.el-tag) {
    flex: 0 0 auto;
  }

  .mobile-data-card__details {
    display: grid;
    gap: 8px;
    margin: 14px 0;
  }

  .mobile-data-card__details > div {
    display: grid;
    grid-template-columns: 88px minmax(0, 1fr);
    gap: 10px;
    align-items: start;
  }

  .mobile-data-card__details dt {
    color: var(--el-text-color-secondary);
  }

  .mobile-data-card__details dd {
    min-width: 0;
    margin: 0;
    text-align: right;
    overflow-wrap: anywhere;
  }

  .mobile-key-value {
    display: block;
    font-size: 12px;
    word-break: break-all;
  }

  .mobile-card-actions {
    display: grid;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    gap: 8px;
  }

  .mobile-card-actions :deep(.el-button) {
    width: 100%;
    min-width: 0;
    min-height: 44px;
    margin-left: 0;
    padding-inline: 8px;
  }

  .web-search-page .toolbar-actions {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }

  .web-search-page .toolbar-actions :deep(.el-button) {
    width: 100%;
    min-height: 44px;
    margin-left: 0;
  }

  .web-search-page .toolbar-actions :deep(.el-button:last-child) {
    grid-column: 1 / -1;
  }

  .channel-test-result {
    min-width: 0;
  }

  .channel-test-output {
    overflow-wrap: anywhere;
    word-break: break-word;
  }

  :global(.web-search-key-drawer) {
    width: 100% !important;
    max-width: 100vw;
  }

  :global(.web-search-key-drawer .el-drawer__header) {
    flex: 0 0 auto;
    margin-bottom: 0;
    padding: 16px;
  }

  :global(.web-search-key-drawer .el-drawer__body) {
    min-height: 0;
    padding: 16px;
    overflow-y: auto;
  }

  :global(.web-search-key-drawer .el-drawer__footer) {
    flex: 0 0 auto;
    padding: 12px 16px calc(12px + env(safe-area-inset-bottom));
  }

  :global(.web-search-key-drawer .el-input__inner),
  :global(.web-search-key-drawer .el-select__input) {
    font-size: 16px;
  }

  :global(.web-search-key-drawer .drawer-footer .el-button) {
    min-height: 44px;
  }
}
</style>

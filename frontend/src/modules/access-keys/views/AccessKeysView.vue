<template>
  <div class="access-keys-page">
    <div class="toolbar">
      <div>
        <h2>API Key 管理</h2>
        <div class="text-muted">用于调用 /v1/* 代理接口；完整 Key 仅创建时显示一次，列表展示脱敏 Key</div>
      </div>
      <div class="toolbar-actions">
        <el-button :icon="Refresh" @click="loadAccessKeys">刷新</el-button>
        <el-button :icon="Download" @click="exportAccessKeys">导出</el-button>
        <el-button :icon="Upload" @click="triggerImportAccessKeys">导入</el-button>
        <input
          ref="importAccessKeysInput"
          type="file"
          accept="application/json,.json"
          style="display:none"
          @change="handleImportAccessKeysFile"
        />
        <el-button type="primary" :icon="Plus" @click="openAccessKeyDialog()">新增 API Key</el-button>
      </div>
    </div>

    <el-row class="access-key-stats" :gutter="12">
      <el-col :span="8" :xs="12">
        <el-statistic title="Key 总数" :value="accessKeys.length" />
      </el-col>
      <el-col :span="8" :xs="12">
        <el-statistic title="启用 Key" :value="enabledAccessKeyCount" />
      </el-col>
      <el-col class="access-key-stats__recent" :span="8" :xs="24">
        <el-statistic
          title="最近使用"
          :value="lastAccessKeyUsedTimestamp"
          :formatter="formatLastAccessKeyUsed"
        />
      </el-col>
    </el-row>

    <div class="table-area desktop-access-key-list">
      <el-table
        v-loading="accessKeysLoading"
        :data="accessKeys"
        row-key="id"
        style="width: 100%; margin-top: 16px"
        empty-text="暂无 API Key"
      >
        <el-table-column v-if="session.isSuperadmin" prop="owner_username" label="用户" min-width="130" show-overflow-tooltip />
        <el-table-column prop="name" label="名称" min-width="160" show-overflow-tooltip />
        <el-table-column prop="masked_key" label="Key" min-width="220" show-overflow-tooltip />
        <el-table-column label="最近使用" width="180">
          <template #default="{ row }">{{ formatTime(row.last_used_at) || "-" }}</template>
        </el-table-column>
        <el-table-column label="状态" width="100">
          <template #default="{ row }">
            <el-tag :type="row.enabled === false ? 'warning' : 'success'">
              {{ row.enabled === false ? "停用" : "启用" }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="300" align="center">
          <template #default="{ row }">
            <div class="inline-actions channel-table-actions">
              <el-button
                size="small"
                :icon="CopyDocument"
                :disabled="!row.key"
                @click="copyText(row.key)"
              >
                复制
              </el-button>
              <el-button
                size="small"
                :type="row.enabled === false ? 'success' : 'warning'"
                plain
                @click="toggleAccessKey(row)"
              >
                {{ row.enabled === false ? "启用" : "停用" }}
              </el-button>
              <el-popconfirm title="删除这个 API Key？" @confirm="deleteAccessKey(row)">
                <template #reference>
                  <el-button size="small" type="danger" :icon="Delete">删除</el-button>
                </template>
              </el-popconfirm>
            </div>
          </template>
        </el-table-column>
      </el-table>
    </div>

    <div v-loading="accessKeysLoading" class="mobile-card-list mobile-access-key-list">
      <el-empty
        v-if="!accessKeysLoading && accessKeys.length === 0"
        description="暂无 API Key"
        :image-size="64"
      />
      <article v-for="row in accessKeys" :key="row.id" class="mobile-data-card">
        <header class="mobile-data-card__header">
          <strong class="mobile-data-card__title">{{ row.name || "未命名 Key" }}</strong>
          <el-tag :type="row.enabled === false ? 'warning' : 'success'">
            {{ row.enabled === false ? "停用" : "启用" }}
          </el-tag>
        </header>

        <dl class="mobile-data-card__details">
          <div v-if="session.isSuperadmin">
            <dt>用户</dt>
            <dd>{{ row.owner_username || "-" }}</dd>
          </div>
          <div>
            <dt>Key</dt>
            <dd><code class="mobile-key-value">{{ row.masked_key || "-" }}</code></dd>
          </div>
          <div>
            <dt>最近使用</dt>
            <dd>{{ formatTime(row.last_used_at) || "-" }}</dd>
          </div>
        </dl>

        <div class="mobile-card-actions">
          <el-button
            :icon="CopyDocument"
            :disabled="!row.key"
            @click="copyText(row.key)"
          >
            复制
          </el-button>
          <el-button
            :type="row.enabled === false ? 'success' : 'warning'"
            plain
            @click="toggleAccessKey(row)"
          >
            {{ row.enabled === false ? "启用" : "停用" }}
          </el-button>
          <el-popconfirm title="删除这个 API Key？" @confirm="deleteAccessKey(row)">
            <template #reference>
              <el-button type="danger" :icon="Delete">删除</el-button>
            </template>
          </el-popconfirm>
        </div>
      </article>
    </div>

    <!-- 新增 API Key Dialog -->
    <el-dialog
      v-model="accessKeyDialogVisible"
      class="access-key-dialog"
      title="新增 API Key"
      width="min(560px, calc(100vw - 24px))"
      :before-close="handleAccessKeyDialogBeforeClose"
      @closed="handleAccessKeyDialogClosed"
    >
      <el-form label-position="top" :model="accessKeyDraft">
        <el-form-item v-if="session.isSuperadmin" label="归属用户">
          <el-select v-model="accessKeyDraft.owner_username" class="full-width" filterable :loading="usersLoading">
            <el-option
              v-for="user in enabledUsers"
              :key="user.username"
              :label="`${user.username} (${user.role === 'superadmin' ? '超级管理员' : '普通用户'})`"
              :value="user.username"
            />
          </el-select>
        </el-form-item>
        <el-form-item label="名称">
          <el-input v-model="accessKeyDraft.name" placeholder="例如：本机 Codex" autocomplete="off" />
        </el-form-item>
        <el-alert
          v-if="createdAccessKey"
          class="created-key-alert"
          type="success"
          :closable="false"
          title="API Key 已创建"
        >
          <div class="created-key-box">
            <code>{{ createdAccessKey.key }}</code>
            <el-button size="small" @click="copyText(createdAccessKey.key)">复制</el-button>
          </div>
        </el-alert>
      </el-form>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="requestCloseAccessKeyDialog">关闭</el-button>
          <el-button type="primary" :loading="accessKeySaving" @click="createAccessKey">创建</el-button>
        </div>
      </template>
    </el-dialog>
  </div>
</template>

<script setup>
import { computed, onMounted, ref } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { ElMessageBox } from "element-plus/es/components/message-box/index.mjs";
import { CopyDocument, Delete, Download, Plus, Refresh, Upload } from "@element-plus/icons-vue";
import { useSessionStore } from "@/modules/auth/stores/session";
import { useUnsavedChanges } from "@/shared/composables/useUnsavedChanges";
import { useAccessKeys } from "../composables/useAccessKeys";

// 过渡期保留 props 声明（集成阶段由 lead 统一移除）；页面不再读取 api/isSuperadmin。
const session = useSessionStore();
const sessionIsSuperadmin = computed(() => session.isSuperadmin);

const {
  keys: accessKeys,
  loading: accessKeysLoading,
  usersLoading,
  saving: accessKeySaving,
  createdKey: createdAccessKey,
  draft: accessKeyDraft,
  draftDirty: accessKeyDraftDirty,
  summary,
  enabledUsers,
  loadAccessKeys,
  loadUsers,
  clearDraftSnapshot,
  openDialog,
  createKey: createAccessKey,
  toggleKey: toggleAccessKey,
  removeKey: deleteAccessKey,
  exportKeys: exportAccessKeys,
  importFromText: importAccessKeysFromText,
  copyKey: copyText,
  formatTime
} = useAccessKeys(() => sessionIsSuperadmin.value);

const enabledAccessKeyCount = computed(() => summary.value.enabledCount);
const lastAccessKeyUsedTimestamp = computed(() => summary.value.lastUsedAt);

const accessKeyDialogVisible = ref(false);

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

async function requestCloseAccessKeyDialog() {
  if (!accessKeyDraftDirty.value) {
    accessKeyDialogVisible.value = false;
    return;
  }
  if (await confirmDiscardChanges()) accessKeyDialogVisible.value = false;
}

async function handleAccessKeyDialogBeforeClose(done) {
  if (!accessKeyDraftDirty.value) {
    done();
    return;
  }
  if (await confirmDiscardChanges()) done();
}

function handleAccessKeyDialogClosed() {
  createdAccessKey.value = null;
  clearDraftSnapshot();
}

useUnsavedChanges({ isDirty: () => accessKeyDraftDirty.value });

function openAccessKeyDialog() {
  openDialog();
  accessKeyDialogVisible.value = true;
}

const importAccessKeysInput = ref(null);

function triggerImportAccessKeys() {
  importAccessKeysInput.value?.click();
}

async function handleImportAccessKeysFile(event) {
  const file = event.target.files?.[0];
  if (!file) return;
  event.target.value = "";
  try {
    const text = await file.text();
    await importAccessKeysFromText(text);
  } catch (error) {
    ElMessage.error(error?.message || "导入失败");
  }
}

function formatLastAccessKeyUsed(value) {
  return value ? formatTime(value) : "-";
}

onMounted(() =>
  Promise.all([loadAccessKeys(), loadUsers()]).catch(() => {
    // 两个请求各自已提示错误，这里只需避免未处理的 rejection。
  }),
);
</script>

<style scoped>
.mobile-access-key-list {
  display: none;
}

@media (max-width: 600px) {
  .desktop-access-key-list {
    display: none;
  }

  .mobile-access-key-list {
    display: grid;
  }

  .access-key-stats {
    row-gap: 12px;
  }

  .access-key-stats :deep(.el-col) {
    min-width: 0;
  }

  .access-key-stats :deep(.el-statistic) {
    min-height: 78px;
    padding: 12px;
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
  }

  .access-key-stats__recent :deep(.el-statistic__content) {
    font-size: 18px;
    overflow-wrap: anywhere;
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

  .mobile-data-card__header {
    display: flex;
    align-items: flex-start;
    justify-content: space-between;
    gap: 12px;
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
    grid-template-columns: 72px minmax(0, 1fr);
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

  .access-keys-page .toolbar-actions {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }

  .access-keys-page .toolbar-actions :deep(.el-button) {
    width: 100%;
    min-height: 44px;
    margin-left: 0;
  }

  .access-keys-page .toolbar-actions :deep(.el-button:last-child) {
    grid-column: 1 / -1;
  }

  :global(.access-key-dialog) {
    max-height: calc(100dvh - 24px);
    margin: 12px auto !important;
    display: flex;
    flex-direction: column;
    overflow: hidden;
  }

  :global(.access-key-dialog .el-dialog__body) {
    min-height: 0;
    padding: 12px 16px 16px;
    overflow-y: auto;
  }

  :global(.access-key-dialog .el-dialog__footer) {
    flex: 0 0 auto;
    padding: 12px 16px calc(12px + env(safe-area-inset-bottom));
  }

  :global(.access-key-dialog .el-input__inner),
  :global(.access-key-dialog .el-select__input) {
    font-size: 16px;
  }

  :global(.access-key-dialog .drawer-footer .el-button) {
    min-height: 44px;
  }

  :global(.access-key-dialog .created-key-box code) {
    overflow-wrap: anywhere;
    word-break: break-all;
  }
}
</style>
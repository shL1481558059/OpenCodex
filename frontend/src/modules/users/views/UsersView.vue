<template>
  <div class="users-page">
    <div class="toolbar">
      <div>
        <h2>用户管理</h2>
        <div class="text-muted">普通用户由超级管理员创建、停用和删除</div>
      </div>
      <div class="toolbar-actions">
        <el-button :icon="Refresh" @click="loadUsers">刷新</el-button>
        <el-button type="primary" :icon="Plus" @click="openUserDialog()">新增用户</el-button>
      </div>
    </div>

    <div class="table-area desktop-user-list">
      <el-table
        v-loading="usersLoading"
        :data="users"
        row-key="username"
        style="width: 100%"
        empty-text="暂无用户"
      >
        <el-table-column prop="username" label="用户名" min-width="160" show-overflow-tooltip />
        <el-table-column label="角色" width="130">
          <template #default="{ row }">
            <el-tag :type="row.role === 'superadmin' ? 'success' : 'info'">
              {{ row.role === "superadmin" ? "超级管理员" : "普通用户" }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="状态" width="100">
          <template #default="{ row }">
            <el-tag :type="row.enabled === false ? 'warning' : 'success'">
              {{ row.enabled === false ? "停用" : "启用" }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="创建时间" width="180">
          <template #default="{ row }">{{ formatTime(row.created_at) || "-" }}</template>
        </el-table-column>
        <el-table-column label="操作" width="340" align="center">
          <template #default="{ row }">
            <div class="inline-actions channel-table-actions">
              <el-button
                size="small"
                :disabled="isProtectedSuperadmin(row)"
                :type="row.enabled === false ? 'success' : 'warning'"
                plain
                @click="toggleUser(row)"
              >
                {{ row.enabled === false ? "启用" : "停用" }}
              </el-button>
              <el-button
                size="small"
                :disabled="row.role === 'superadmin'"
                :icon="Edit"
                @click="openResetPasswordDialog(row)"
              >
                重置密码
              </el-button>
              <el-popconfirm
                :title="`删除用户 ${row.username}？`"
                @confirm="deleteUser(row)"
              >
                <template #reference>
                  <el-button
                    size="small"
                    type="danger"
                    :icon="Delete"
                    :disabled="isCurrentUser(row)"
                  >
                    删除
                  </el-button>
                </template>
              </el-popconfirm>
            </div>
          </template>
        </el-table-column>
      </el-table>
    </div>

    <div v-loading="usersLoading" class="mobile-card-list mobile-user-list">
      <el-empty
        v-if="!usersLoading && users.length === 0"
        description="暂无用户"
        :image-size="64"
      />
      <article v-for="row in users" :key="row.username" class="mobile-data-card">
        <header class="mobile-data-card__header">
          <strong class="mobile-data-card__title">{{ row.username }}</strong>
          <div class="mobile-data-card__tags">
            <el-tag :type="row.role === 'superadmin' ? 'success' : 'info'">
              {{ row.role === "superadmin" ? "超级管理员" : "普通用户" }}
            </el-tag>
            <el-tag :type="row.enabled === false ? 'warning' : 'success'">
              {{ row.enabled === false ? "停用" : "启用" }}
            </el-tag>
          </div>
        </header>

        <dl class="mobile-data-card__details">
          <div>
            <dt>创建时间</dt>
            <dd>{{ formatTime(row.created_at) || "-" }}</dd>
          </div>
        </dl>

        <div class="mobile-card-actions">
          <el-button
            :disabled="isProtectedSuperadmin(row)"
            :type="row.enabled === false ? 'success' : 'warning'"
            plain
            @click="toggleUser(row)"
          >
            {{ row.enabled === false ? "启用" : "停用" }}
          </el-button>
          <el-button
            :disabled="row.role === 'superadmin'"
            :icon="Edit"
            @click="openResetPasswordDialog(row)"
          >
            重置密码
          </el-button>
          <el-popconfirm
            :title="`删除用户 ${row.username}？`"
            @confirm="deleteUser(row)"
          >
            <template #reference>
              <el-button
                type="danger"
                :icon="Delete"
                :disabled="isCurrentUser(row)"
              >
                删除
              </el-button>
            </template>
          </el-popconfirm>
        </div>
      </article>
    </div>

    <!-- 新增用户 Dialog -->
    <el-dialog
      v-model="userDialogVisible"
      class="user-form-dialog"
      title="新增用户"
      width="min(520px, calc(100vw - 24px))"
      :before-close="handleUserDialogBeforeClose"
      @closed="resetCreateDraft"
    >
      <el-form label-position="top" :model="userDraft">
        <el-form-item label="用户名">
          <el-input v-model="userDraft.username" autocomplete="off" />
        </el-form-item>
        <el-form-item label="密码">
          <el-input v-model="userDraft.password" type="password" show-password autocomplete="new-password" />
        </el-form-item>
        <el-form-item label="启用">
          <el-switch v-model="userDraft.enabled" />
        </el-form-item>
      </el-form>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="requestCloseUserDialog">取消</el-button>
          <el-button type="primary" :loading="userSaving" @click="createUser">创建用户</el-button>
        </div>
      </template>
    </el-dialog>

    <!-- 重置密码 Dialog -->
    <el-dialog
      v-model="resetPasswordDialogVisible"
      class="user-form-dialog"
      title="重置密码"
      width="min(520px, calc(100vw - 24px))"
      :before-close="handleResetPasswordDialogBeforeClose"
      @closed="clearResetPasswordDraft"
    >
      <el-form label-position="top" :model="resetPasswordDraft">
        <el-form-item label="用户名">
          <el-input v-model="resetPasswordDraft.username" disabled />
        </el-form-item>
        <el-form-item label="新密码">
          <el-input v-model="resetPasswordDraft.password" type="password" show-password autocomplete="new-password" />
        </el-form-item>
      </el-form>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="requestCloseResetPasswordDialog">取消</el-button>
          <el-button type="primary" :loading="resetPasswordSaving" @click="resetUserPassword">保存</el-button>
        </div>
      </template>
    </el-dialog>
  </div>
</template>

<script setup>
import { onMounted, ref } from "vue";
import { ElMessageBox } from "element-plus/es/components/message-box/index.mjs";
import { Delete, Edit, Plus, Refresh } from "@element-plus/icons-vue";
import { useSessionStore } from "@/modules/auth/stores/session";
import { useUnsavedChanges } from "@/shared/composables/useUnsavedChanges";
import { useUsers } from "../composables/useUsers";

// 过渡期保留 props 声明（集成阶段由 lead 统一移除）；页面不再读取 api/currentUser。
const session = useSessionStore();

const {
  users,
  loading: usersLoading,
  saving: userSaving,
  resettingPassword: resetPasswordSaving,
  createDraft: userDraft,
  resetDraft: resetPasswordDraft,
  createDraftDirty: isCreateUserDraftDirty,
  resetDraftDirty: isResetPasswordDraftDirty,
  loadUsers,
  resetCreateDraft,
  createNewUser,
  toggleUser,
  removeUser,
  openResetPassword,
  clearResetPasswordDraft,
  submitResetPassword,
  isRowProtected,
  isRowCurrentUser,
  formatTime
} = useUsers({ currentUsername: () => session.user?.username ?? "" });

const userDialogVisible = ref(false);
const resetPasswordDialogVisible = ref(false);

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

/** 页面级脏状态：两个弹窗都只在打开且草稿真正有输入时算脏。 */
function isPageDirty() {
  return (
    (userDialogVisible.value && isCreateUserDraftDirty.value) ||
    (resetPasswordDialogVisible.value && isResetPasswordDraftDirty.value)
  );
}

async function requestCloseUserDialog() {
  if (!isCreateUserDraftDirty.value) {
    userDialogVisible.value = false;
    return;
  }
  if (await confirmDiscardChanges()) userDialogVisible.value = false;
}

async function handleUserDialogBeforeClose(done) {
  if (!isCreateUserDraftDirty.value) {
    done();
    return;
  }
  if (await confirmDiscardChanges()) done();
}

async function requestCloseResetPasswordDialog() {
  if (!isResetPasswordDraftDirty.value) {
    resetPasswordDialogVisible.value = false;
    return;
  }
  if (await confirmDiscardChanges()) resetPasswordDialogVisible.value = false;
}

async function handleResetPasswordDialogBeforeClose(done) {
  if (!isResetPasswordDraftDirty.value) {
    done();
    return;
  }
  if (await confirmDiscardChanges()) done();
}

useUnsavedChanges({ isDirty: isPageDirty });

function openUserDialog() {
  resetCreateDraft();
  userDialogVisible.value = true;
}

async function createUser() {
  if (await createNewUser()) {
    userDialogVisible.value = false;
  }
}

function openResetPasswordDialog(row) {
  openResetPassword(row);
  resetPasswordDialogVisible.value = true;
}

async function resetUserPassword() {
  if (await submitResetPassword()) {
    resetPasswordDialogVisible.value = false;
  }
}

function isProtectedSuperadmin(row) {
  return isRowProtected(row);
}

function isCurrentUser(row) {
  return isRowCurrentUser(row);
}

function deleteUser(row) {
  return removeUser(row);
}

onMounted(() => loadUsers());
</script>

<style scoped>
.mobile-user-list {
  display: none;
}

@media (max-width: 600px) {
  .desktop-user-list {
    display: none;
  }

  .mobile-user-list {
    display: grid;
  }

  .mobile-card-list {
    position: relative;
    gap: 12px;
    min-height: 96px;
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
    padding-top: 3px;
    font-size: 15px;
    line-height: 1.45;
    overflow-wrap: anywhere;
  }

  .mobile-data-card__tags {
    display: flex;
    flex: 0 0 auto;
    justify-content: flex-end;
    gap: 6px;
    flex-wrap: wrap;
    max-width: 62%;
  }

  .mobile-data-card__details {
    margin: 14px 0;
  }

  .mobile-data-card__details > div {
    display: grid;
    grid-template-columns: 72px minmax(0, 1fr);
    gap: 10px;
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
    padding-inline: 6px;
  }

  .users-page .toolbar-actions {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
  }

  .users-page .toolbar-actions :deep(.el-button) {
    width: 100%;
    min-height: 44px;
    margin-left: 0;
  }

  :global(.user-form-dialog) {
    max-height: calc(100dvh - 24px);
    margin: 12px auto !important;
    display: flex;
    flex-direction: column;
    overflow: hidden;
  }

  :global(.user-form-dialog .el-dialog__body) {
    min-height: 0;
    padding: 12px 16px 16px;
    overflow-y: auto;
  }

  :global(.user-form-dialog .el-dialog__footer) {
    flex: 0 0 auto;
    padding: 12px 16px calc(12px + env(safe-area-inset-bottom));
  }

  :global(.user-form-dialog .el-input__inner) {
    font-size: 16px;
  }

  :global(.user-form-dialog .el-form-item) {
    min-width: 0;
  }

  :global(.user-form-dialog .drawer-footer .el-button) {
    min-height: 44px;
  }
}
</style>
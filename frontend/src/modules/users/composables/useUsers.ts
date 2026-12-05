import { computed, onUnmounted, reactive, ref } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { formatUnixSeconds } from "@/shared/utils/datetime";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import {
  createUser,
  deleteUser,
  listUsers,
  updateUser,
  type UserRow,
} from "../api/users";
import {
  buildCreateUserPayload,
  buildResetPasswordPayload,
  buildToggleUserPayload,
  isCurrentUser,
  isProtectedSuperadmin,
} from "../state/userState";

export interface UserCreateDraftState {
  username: string;
  password: string;
  enabled: boolean;
}

export interface ResetPasswordDraftState {
  username: string;
  password: string;
}

export interface UseUsersOptions {
  /** 当前登录用户名，来自页面里的 `session.user`（页面不再通过 props 接收）。 */
  currentUsername: () => string;
}

/**
 * 用户管理页面的请求编排：列表、创建、启停、删除、重置密码。
 *
 * 列表请求可被刷新取消并带代次守卫；卸载时中断在途请求。
 */
export function useUsers(options: UseUsersOptions) {
  const users = ref<UserRow[]>([]);
  const loading = ref(false);
  const saving = ref(false);
  const resettingPassword = ref(false);
  const createDraft = reactive<UserCreateDraftState>({ username: "", password: "", enabled: true });
  const resetDraft = reactive<ResetPasswordDraftState>({ username: "", password: "" });

  /** 新建用户弹窗：用户名或密码有输入即视为未保存修改（打开时会重置为空）。 */
  const createDraftDirty = computed(
    () => createDraft.username.trim() !== "" || createDraft.password !== "",
  );
  /** 重置密码弹窗：新密码有输入即视为未保存修改（打开时密码会清空）。 */
  const resetDraftDirty = computed(() => resetDraft.password !== "");

  const listScope = createRequestScope();
  const listGeneration = createGenerationGuard();

  async function loadUsers(): Promise<void> {
    const generation = listGeneration.next();
    const signal = listScope.begin();
    loading.value = true;
    try {
      const data = await listUsers(signal);
      if (!listGeneration.isCurrent(generation)) return;
      users.value = Array.isArray(data?.users) ? data.users : [];
    } catch (error) {
      if (isAbortError(error)) return;
      if (!listGeneration.isCurrent(generation)) return;
      ElMessage.error(error instanceof Error ? error.message : "加载用户失败");
    } finally {
      if (listGeneration.isCurrent(generation)) {
        loading.value = false;
      }
    }
  }

  function resetCreateDraft(): void {
    createDraft.username = "";
    createDraft.password = "";
    createDraft.enabled = true;
  }

  async function createNewUser(): Promise<boolean> {
    saving.value = true;
    try {
      await createUser(buildCreateUserPayload(createDraft));
      await loadUsers();
      ElMessage.success(`用户 ${createDraft.username} 创建成功`);
      return true;
    } catch (error) {
      ElMessage.error(error instanceof Error ? error.message : "创建用户失败");
      return false;
    } finally {
      saving.value = false;
    }
  }

  async function toggleUser(row: UserRow): Promise<void> {
    try {
      await updateUser(row.username, buildToggleUserPayload(row.enabled === false));
      await loadUsers();
    } catch (error) {
      ElMessage.error(error instanceof Error ? error.message : "更新用户失败");
    }
  }

  async function removeUser(row: UserRow): Promise<void> {
    try {
      await deleteUser(row.username);
      await loadUsers();
    } catch (error) {
      ElMessage.error(error instanceof Error ? error.message : "删除用户失败");
    }
  }

  function openResetPassword(row: UserRow): void {
    resetDraft.username = row.username;
    resetDraft.password = "";
  }

  /** 关闭重置密码弹窗后清空密码，避免残留输入让路由离开保护误判。 */
  function clearResetPasswordDraft(): void {
    resetDraft.password = "";
  }

  async function submitResetPassword(): Promise<boolean> {
    resettingPassword.value = true;
    try {
      await updateUser(resetDraft.username, buildResetPasswordPayload(resetDraft.password));
      ElMessage.success("密码已重置");
      return true;
    } catch (error) {
      ElMessage.error(error instanceof Error ? error.message : "重置密码失败");
      return false;
    } finally {
      resettingPassword.value = false;
    }
  }

  function isRowProtected(row: UserRow): boolean {
    return isProtectedSuperadmin(row);
  }

  function isRowCurrentUser(row: UserRow): boolean {
    return isCurrentUser(row, options.currentUsername());
  }

  const formatTime = formatUnixSeconds;

  onUnmounted(() => {
    listScope.abort();
  });

  return {
    users,
    loading,
    saving,
    resettingPassword,
    createDraft,
    resetDraft,
    createDraftDirty,
    resetDraftDirty,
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
    formatTime,
  };
}

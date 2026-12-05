import { computed, onUnmounted, reactive, ref } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { copyText } from "@/shared/utils/clipboard";
import { formatUnixSeconds } from "@/shared/utils/datetime";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import { downloadJson } from "@/shared/utils/download";
import {
  createApiKey,
  deleteApiKey,
  importApiKeys,
  listApiKeys,
  listOwnerUsers,
  updateApiKey,
  type AccessApiKey,
  type OwnerUserRow,
} from "../api/apiKeys";
import {
  buildApiKeyExportPayload,
  buildCreateApiKeyPayload,
  buildToggleApiKeyPayload,
  parseApiKeyImportText,
  summarizeApiKeys,
} from "../state/apiKeyState";

export interface AccessKeyDraft {
  owner_username: string;
  name: string;
}

/**
 * API Key 页面的请求编排：列表、归属用户下拉、创建、启停、删除、导入导出。
 *
 * - 列表请求可被下一次刷新取消，并用代次守卫防止过期响应覆盖新状态；
 * - 卸载时中断在途请求；
 * - 错误提示与「不修改已提交数据」成对出现（失败时仅保留用户输入）。
 */
export function useAccessKeys(isSuperadmin: () => boolean) {
  const keys = ref<AccessApiKey[]>([]);
  const users = ref<OwnerUserRow[]>([]);
  const loading = ref(false);
  const usersLoading = ref(false);
  const saving = ref(false);
  const createdKey = ref<AccessApiKey | null>(null);
  const draft = reactive<AccessKeyDraft>({ owner_username: "", name: "" });
  /** 打开弹窗时的草稿快照签名；为 null 表示弹窗未打开，不参与脏判定。 */
  const draftSnapshot = ref<string | null>(null);

  const listScope = createRequestScope();
  const listGeneration = createGenerationGuard();
  const usersScope = createRequestScope();
  const usersGeneration = createGenerationGuard();

  const summary = computed(() => summarizeApiKeys(keys.value));
  const enabledUsers = computed(() => users.value.filter((user) => user.enabled !== false));

  function draftSignature(value: AccessKeyDraft): string {
    return JSON.stringify([value.owner_username, value.name]);
  }

  /** 新建 Key 弹窗是否相对打开时快照有修改（打开但未修改不算脏）。 */
  const draftDirty = computed(
    () => draftSnapshot.value !== null && draftSignature(draft) !== draftSnapshot.value,
  );

  async function loadAccessKeys(): Promise<void> {
    const generation = listGeneration.next();
    const signal = listScope.begin();
    loading.value = true;
    try {
      const data = await listApiKeys({ signal });
      if (!listGeneration.isCurrent(generation)) return;
      keys.value = Array.isArray(data?.keys) ? data.keys : [];
    } catch (error) {
      if (isAbortError(error)) return;
      if (!listGeneration.isCurrent(generation)) return;
      ElMessage.error(error instanceof Error ? error.message : "加载 API Key 失败");
    } finally {
      if (listGeneration.isCurrent(generation)) {
        loading.value = false;
      }
    }
  }

  async function loadUsers(): Promise<void> {
    if (!isSuperadmin()) {
      users.value = [];
      usersLoading.value = false;
      return;
    }

    const generation = usersGeneration.next();
    const signal = usersScope.begin();
    usersLoading.value = true;
    try {
      const data = await listOwnerUsers(signal);
      if (!usersGeneration.isCurrent(generation)) return;
      users.value = Array.isArray(data?.users) ? data.users : [];
    } catch (error) {
      if (isAbortError(error)) return;
      if (!usersGeneration.isCurrent(generation)) return;
      ElMessage.error(error instanceof Error ? error.message : "加载用户列表失败");
    } finally {
      if (usersGeneration.isCurrent(generation)) {
        usersLoading.value = false;
      }
    }
  }

  function resetDraft(): void {
    draft.owner_username = "";
    draft.name = "";
    createdKey.value = null;
  }

  function openDialog(): void {
    resetDraft();
    draftSnapshot.value = draftSignature(draft);
  }

  /** 关闭弹窗后清理快照，避免已放弃的输入继续触发路由离开保护。 */
  function clearDraftSnapshot(): void {
    draftSnapshot.value = null;
  }

  async function createKey(): Promise<AccessApiKey | null> {
    saving.value = true;
    try {
      const data = await createApiKey(buildCreateApiKeyPayload(draft, isSuperadmin()));
      createdKey.value = data?.key ?? null;
      await loadAccessKeys();
      // 创建已成功落库：当前草稿即「已保存」状态，关闭弹窗不再拦截。
      draftSnapshot.value = draftSignature(draft);
      return createdKey.value;
    } catch (error) {
      ElMessage.error(error instanceof Error ? error.message : "创建 API Key 失败");
      return null;
    } finally {
      saving.value = false;
    }
  }

  async function toggleKey(row: AccessApiKey): Promise<void> {
    try {
      await updateApiKey(row.id, buildToggleApiKeyPayload(row.enabled));
      await loadAccessKeys();
    } catch (error) {
      ElMessage.error(error instanceof Error ? error.message : "更新 API Key 失败");
    }
  }

  async function removeKey(row: AccessApiKey): Promise<void> {
    try {
      await deleteApiKey(row.id);
      await loadAccessKeys();
    } catch (error) {
      ElMessage.error(error instanceof Error ? error.message : "删除 API Key 失败");
    }
  }

  function exportKeys(): void {
    downloadJson(
      `api-keys-${Date.now()}.json`,
      buildApiKeyExportPayload(keys.value),
    );
    ElMessage.success("API Key 已导出（含明文，请妥善保管）");
  }

  /** 解析导入文件并提交；解析失败或请求失败都不改动已提交的列表。 */
  async function importFromText(text: string): Promise<boolean> {
    const parsed = parseApiKeyImportText(text);
    if (!parsed.ok) {
      ElMessage.error(parsed.error);
      return false;
    }

    try {
      await importApiKeys({ keys: parsed.keys });
      ElMessage.success("API Key 导入成功");
      await loadAccessKeys();
      return true;
    } catch (error) {
      ElMessage.error(error instanceof Error ? error.message : "导入失败");
      return false;
    }
  }

  async function copyKey(text: string): Promise<void> {
    const ok = await copyText(text);
    if (ok) {
      ElMessage.success("已复制");
    } else {
      ElMessage.error("复制失败，请手动选择文本复制");
    }
  }

  const formatTime = formatUnixSeconds;

  onUnmounted(() => {
    listScope.abort();
    usersScope.abort();
  });

  return {
    keys,
    users,
    loading,
    usersLoading,
    saving,
    createdKey,
    draft,
    draftDirty,
    summary,
    enabledUsers,
    loadAccessKeys,
    loadUsers,
    resetDraft,
    clearDraftSnapshot,
    openDialog,
    createKey,
    toggleKey,
    removeKey,
    exportKeys,
    importFromText,
    copyKey,
    formatTime,
  };
}

import { computed, onUnmounted, reactive, ref } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { toErrorMessage } from "@/shared/http/client";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import { isTauriRuntime, restartBackend } from "@/shared/platform/tauriBackend";
import { getSystemSettings, updateSystemSettings, type SystemSettings } from "../api/systemSettings";
import {
  DEFAULT_ACCESS_MODE,
  DEFAULT_PORT,
  bindHostLabel,
  buildServiceUpdatePayload,
  isServiceDraftDirty,
  restartRedirectUrl,
  toServiceDraft,
  type ServiceDraft,
} from "../state/systemSettingsState";

const ACCESS_MODE_OPTIONS = [
  { label: "仅本地访问", value: "localhost" },
  { label: "局域网访问", value: "lan" },
];

/**
 * 服务配置：访问范围与监听端口，以及保存后的 Tauri 重启流程。
 *
 * 草稿（`draft`）与已提交数据（`committed`）分离：保存成功才回填，
 * 失败时保留草稿且不改动已提交数据。
 */
export function useServiceSettings() {
  const loading = ref(false);
  const saving = ref(false);
  const restarting = ref(false);
  const restartRequired = ref(false);
  const committed = ref<SystemSettings | null>(null);
  const draft = reactive<ServiceDraft>({
    access_mode: DEFAULT_ACCESS_MODE,
    port: DEFAULT_PORT,
  });
  const tauriRuntime = isTauriRuntime();

  const loadScope = createRequestScope();
  const loadGeneration = createGenerationGuard();

  const hostLabel = computed(() => bindHostLabel(committed.value?.bind_host));

  /** 草稿与已提交服务端配置不一致时为真；加载/保存成功回填后自动复位。 */
  const dirty = computed(() => isServiceDraftDirty(committed.value, draft));

  function applyCommitted(data: SystemSettings): void {
    committed.value = data;
    const next = toServiceDraft(data);
    draft.access_mode = next.access_mode;
    draft.port = next.port;
    restartRequired.value = data?.restart_required === true;
  }

  async function load(): Promise<void> {
    const generation = loadGeneration.next();
    const signal = loadScope.begin();
    loading.value = true;
    try {
      const data = await getSystemSettings(signal);
      if (!loadGeneration.isCurrent(generation)) return;
      applyCommitted(data);
    } catch (error) {
      if (isAbortError(error)) return;
      if (!loadGeneration.isCurrent(generation)) return;
      ElMessage.error(toErrorMessage(error));
    } finally {
      if (loadGeneration.isCurrent(generation)) {
        loading.value = false;
      }
    }
  }

  async function save(): Promise<void> {
    saving.value = true;
    try {
      const data = await updateSystemSettings(buildServiceUpdatePayload(draft));
      applyCommitted(data);
      ElMessage.success(restartRequired.value ? "配置已保存，重启后生效" : "配置已保存");
    } catch (error) {
      if (isAbortError(error)) return;
      ElMessage.error(toErrorMessage(error));
    } finally {
      saving.value = false;
    }
  }

  async function restart(): Promise<void> {
    restarting.value = true;
    try {
      const result = await restartBackend();
      window.location.href = restartRedirectUrl(result?.admin_url, committed.value?.admin_url);
    } catch (error) {
      ElMessage.error(toErrorMessage(error));
    } finally {
      restarting.value = false;
    }
  }

  onUnmounted(() => {
    loadScope.abort();
  });

  return {
    loading,
    saving,
    restarting,
    restartRequired,
    committed,
    draft,
    tauriRuntime,
    accessModeOptions: ACCESS_MODE_OPTIONS,
    hostLabel,
    dirty,
    load,
    save,
    restart,
  };
}

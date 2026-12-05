import { computed, onUnmounted, reactive, ref } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { toErrorMessage } from "@/shared/http/client";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import { getProxySettings, updateProxySettings, type ProxySettingsResponse } from "../api/systemSettings";
import {
  buildProxyUpdatePayload,
  isProxyDraftDirty,
  toProxyDraft,
  type ProxyDraft,
} from "../state/systemSettingsState";

/**
 * 汇率设置 + 代理策略（两者共用 `/system-settings/proxy-settings` 键值集合）。
 *
 * 已提交数据（`committed`）只在请求成功时回填；保存失败时草稿与已提交数据都保持不变。
 */
export function useProxySettings() {
  const loading = ref(false);
  const saving = ref(false);
  const committed = ref<ProxySettingsResponse | null>(null);
  const draft = reactive<ProxyDraft>({ intercept_probe_requests: false, usd_cny_rate: 7.25 });

  const loadScope = createRequestScope();
  const loadGeneration = createGenerationGuard();

  /** 草稿与已提交代理设置不一致时为真；加载/保存成功回填后自动复位。 */
  const dirty = computed(() => isProxyDraftDirty(committed.value, draft));

  function applyCommitted(response: ProxySettingsResponse): void {
    committed.value = response;
    Object.assign(draft, toProxyDraft(response));
  }

  async function load(): Promise<void> {
    const generation = loadGeneration.next();
    const signal = loadScope.begin();
    loading.value = true;
    try {
      const data = await getProxySettings(signal);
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
      const data = await updateProxySettings({
        key: "intercept_probe_requests",
        value: buildProxyUpdatePayload("intercept_probe_requests", draft).value,
      });
      applyCommitted(data);
      ElMessage.success("探测设置已保存");
    } catch (error) {
      if (isAbortError(error)) return;
      ElMessage.error(toErrorMessage(error));
    } finally {
      saving.value = false;
    }
  }

  async function saveUsdCnyRate(): Promise<void> {
    saving.value = true;
    try {
      const data = await updateProxySettings({
        key: "usd_cny_rate",
        value: buildProxyUpdatePayload("usd_cny_rate", draft).value,
      });
      applyCommitted(data);
      ElMessage.success("汇率已保存");
    } catch (error) {
      if (isAbortError(error)) return;
      ElMessage.error(toErrorMessage(error));
    } finally {
      saving.value = false;
    }
  }

  onUnmounted(() => {
    loadScope.abort();
  });

  return {
    loading,
    saving,
    committed,
    draft,
    dirty,
    load,
    save,
    saveUsdCnyRate,
  };
}

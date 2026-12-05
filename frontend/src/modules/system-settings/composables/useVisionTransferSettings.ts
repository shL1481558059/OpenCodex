import { computed, onUnmounted, reactive, ref } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { toErrorMessage } from "@/shared/http/client";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import {
  deleteVisionTransferSettings,
  getVisionTransferSettings,
  listVisionTransferCandidates,
  saveVisionTransferSettings,
} from "../api/visionTransfer";
import { listOwnerOptions } from "../api/serviceSettings";
import {
  applyCandidates,
  applyServerSettings,
  canSave,
  channelOptions,
  createVisionTransferState,
  hasCandidates,
  hasModelCapability,
  isVisionTransferDraftDirty,
  modelOptions,
  selectChannel,
  statusSummary,
  toSaveRequest,
  validationMessage,
} from "../state/visionTransferState";
import { toOwnerOptions } from "../state/systemSettingsState";

/**
 * 图片识别转移模型：候选渠道/模型、归属用户切换、保存与清除。
 *
 * 切换归属用户属于「可被下一次动作替代」的请求：使用请求作用域 + 代次守卫，
 * 避免旧 owner 的响应覆盖新 owner 的草稿。
 */
export function useVisionTransferSettings(isSuperadmin: () => boolean) {
  const loading = ref(false);
  const saving = ref(false);
  const deleting = ref(false);
  const owner = ref("");
  const ownerOptions = ref<Array<{ value: string; label: string }>>([]);
  const state = reactive(createVisionTransferState());
  const draft = state.draft;

  const loadScope = createRequestScope();
  const loadGeneration = createGenerationGuard();

  const channelOptionList = computed(() => channelOptions(state));
  const primaryModelOptionList = computed(() => modelOptions(state, draft.primary.channelId));
  const fallbackModelOptionList = computed(() => modelOptions(state, draft.fallback.channelId));
  const hasCandidateModels = computed(() => hasCandidates(state));
  /** 草稿与已保存的服务端配置不一致时为真；加载/保存成功回填后自动复位。 */
  const dirty = computed(() => isVisionTransferDraftDirty(state));
  const validation = computed(() => validationMessage(state));
  const canSubmit = computed(() => canSave(state));
  const primaryStatus = computed(() => statusSummary(state.server.primary));
  const fallbackStatus = computed(() => statusSummary(state.server.fallback));
  const fallbackEmpty = computed(() => !draft.fallback.channelId && !draft.fallback.model);
  const fallbackHint = computed(() =>
    hasModelCapability(state, draft.fallback)
      ? "兜底命中不支持图片的模型：主视觉渠道失败时，带图片的请求会直接失败"
      : "未配置兜底：主视觉渠道失败时，带图片的请求会直接失败",
  );
  const candidateEmptyHint = computed(() =>
    isSuperadmin()
      ? "该用户名下没有已启用且标注支持图片的模型，请先到「渠道配置」添加视觉渠道，并在「模型信息」里标注 supports_image"
      : "你名下没有已启用且标注支持图片的模型，请先在「渠道配置」添加视觉渠道，或联系管理员标注模型的图片能力",
  );

  function onChannelChange(group: "primary" | "fallback", value: string): void {
    selectChannel(state, group, value);
  }

  async function loadOwnerOptions(): Promise<void> {
    if (!isSuperadmin()) return;
    try {
      ownerOptions.value = toOwnerOptions(await listOwnerOptions());
    } catch (error) {
      if (isAbortError(error)) return;
      ElMessage.error(toErrorMessage(error));
    }
  }

  async function load(): Promise<void> {
    const generation = loadGeneration.next();
    const signal = loadScope.begin();
    loading.value = true;
    try {
      const ownerUsername = owner.value || undefined;
      const [settingsData, candidatesData] = await Promise.all([
        getVisionTransferSettings(ownerUsername, signal),
        listVisionTransferCandidates(ownerUsername, signal),
      ]);
      if (!loadGeneration.isCurrent(generation)) return;
      applyCandidates(state, candidatesData?.candidates);
      applyServerSettings(state, settingsData);
      owner.value = settingsData?.owner_username || owner.value;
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
      const data = await saveVisionTransferSettings(toSaveRequest(state, owner.value));
      // 保存成功后才用服务端返回回填草稿与已提交状态；失败时两者都保持不变。
      applyServerSettings(state, data);
      ElMessage.success("配置已保存，立即生效");
    } catch (error) {
      if (isAbortError(error)) return;
      ElMessage.error(toErrorMessage(error));
    } finally {
      saving.value = false;
    }
  }

  async function remove(): Promise<void> {
    deleting.value = true;
    try {
      await deleteVisionTransferSettings(owner.value || undefined);
      await load();
      ElMessage.success("配置已清除");
    } catch (error) {
      if (isAbortError(error)) return;
      ElMessage.error(toErrorMessage(error));
    } finally {
      deleting.value = false;
    }
  }

  onUnmounted(() => {
    loadScope.abort();
  });

  return {
    loading,
    saving,
    deleting,
    owner,
    ownerOptions,
    state,
    draft,
    dirty,
    channelOptions: channelOptionList,
    primaryModelOptions: primaryModelOptionList,
    fallbackModelOptions: fallbackModelOptionList,
    hasCandidates: hasCandidateModels,
    validation,
    canSave: canSubmit,
    primaryStatus,
    fallbackStatus,
    fallbackEmpty,
    fallbackHint,
    candidateEmptyHint,
    onChannelChange,
    loadOwnerOptions,
    load,
    save,
    remove,
  };
}

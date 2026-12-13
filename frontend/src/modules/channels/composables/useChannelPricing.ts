import { computed, getCurrentScope, onScopeDispose, reactive, ref } from "vue";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import {
  getChannelModelInfos,
  listModelProviders,
  restoreChannelModelInfo,
  upsertChannelModelInfo,
  type Channel,
  type ChannelModelInfoItem,
  type ModelProvider
} from "../api/channels";
import {
  buildModelEditorPayload,
  createChannelModelEditorDraft,
  createModelEditorDraft,
  effectiveChannelModel,
  modelCatalogText
} from "@/modules/model-catalog/state/modelEditorState.js";
import { channelPricingRowKey } from "../state/channelPricing";
import { createEditSnapshot, isEditSnapshotDirty } from "../state/channelEditSnapshot";

/** 可注入的领域 API（测试用）。 */
export interface ChannelPricingApi {
  getChannelModelInfos: typeof getChannelModelInfos;
  listModelProviders: typeof listModelProviders;
  upsertChannelModelInfo: typeof upsertChannelModelInfo;
  restoreChannelModelInfo: typeof restoreChannelModelInfo;
}

export interface UseChannelPricingOptions {
  api?: Partial<ChannelPricingApi>;
}

/** 工厂初始草稿没有渠道关系字段，打开渠道模型编辑后才由原工厂填入。 */
export type ChannelPricingEditorDraft = ReturnType<typeof createModelEditorDraft> & {
  request_model?: string;
  upstream_model?: string;
};

const defaultApi: ChannelPricingApi = {
  getChannelModelInfos,
  listModelProviders,
  upsertChannelModelInfo,
  restoreChannelModelInfo
};

/**
 * 渠道模型定价编辑组合式。
 *
 * 只读依赖 model-catalog 的 state/组件（模型编辑器草稿与 payload 构建），
 * 不修改该模块的文件路径与导出。
 */
export function useChannelPricing(options: UseChannelPricingOptions = {}) {
  const api: ChannelPricingApi = { ...defaultApi, ...options.api };
  const visible = ref(false);
  const editorVisible = ref(false);
  const loading = ref(false);
  const saving = ref(false);
  const restoringId = ref("");
  const rows = ref<ChannelModelInfoItem[]>([]);
  const channel = ref<Channel | null>(null);
  const catalogText = ref("{}");
  const draft = reactive<ChannelPricingEditorDraft>(createModelEditorDraft());
  const providers = ref<ModelProvider[]>([]);
  const editorSnapshot = ref<string | null>(null);

  /** 模型信息编辑弹窗的未保存修改：比较打开时快照与当前草稿/ Catalog 文本。 */
  const editorDirty = computed(() =>
    isEditSnapshotDirty(editorSnapshot.value, { draft, catalogText: catalogText.value }),
  );

  let active = true;
  const scope = createRequestScope();
  const guard = createGenerationGuard();

  /** 模型供应商只读加载（失败时保持空列表，与迁移前一致）。 */
  async function loadProviders(): Promise<void> {
    if (providers.value.length > 0) {
      return;
    }

    try {
      const data = await api.listModelProviders();
      providers.value = Array.isArray(data?.providers) ? data.providers : [];
    } catch {
      providers.value = [];
    }
  }

  /** 加载当前渠道的模型信息行；切换渠道时旧响应由代次守卫丢弃。 */
  async function loadRows(): Promise<void> {
    const channelId = channel.value?.id;
    if (!channelId) {
      return;
    }

    const generation = guard.next();
    const signal = scope.begin();
    loading.value = true;
    try {
      const data = await api.getChannelModelInfos(channelId, signal);
      if (!active || !guard.isCurrent(generation)) return;
      rows.value = Array.isArray(data?.models) ? data.models : [];
    } catch (error) {
      if (!active || !guard.isCurrent(generation) || isAbortError(error)) return;
      throw error;
    } finally {
      if (guard.isCurrent(generation)) loading.value = false;
    }
  }

  /** 打开渠道定价弹窗。 */
  async function open(nextChannel: Channel): Promise<void> {
    channel.value = nextChannel;
    rows.value = [];
    visible.value = true;
    await loadProviders();
    await loadRows();
  }

  /** 打开模型信息编辑弹窗。 */
  function openEditor(row: ChannelModelInfoItem): void {
    Object.assign(draft, createChannelModelEditorDraft(row, providers.value[0]?.code || ""));
    catalogText.value = modelCatalogText(effectiveChannelModel(row), row.request_model) as string;
    editorSnapshot.value = createEditSnapshot({ draft, catalogText: catalogText.value });
    editorVisible.value = true;
  }

  /** 重置编辑弹窗快照（正常关闭/保存成功后调用）。 */
  function resetEditorDirty(): void {
    editorSnapshot.value = null;
  }

  /** 关闭模型信息编辑弹窗并丢弃脏标记。 */
  function closeEditor(): void {
    resetEditorDirty();
    editorVisible.value = false;
  }

  /** 保存渠道模型信息覆盖。 */
  async function save(): Promise<void> {
    const channelId = channel.value?.id;
    if (!channelId) {
      throw new Error("渠道 ID 不能为空");
    }

    saving.value = true;
    try {
      const payload = buildModelEditorPayload(draft, catalogText.value, true);
      await api.upsertChannelModelInfo(channelId, payload);
      closeEditor();
      await loadRows();
    } finally {
      saving.value = false;
    }
  }

  /** 恢复为全局模型信息。 */
  async function restore(row: ChannelModelInfoItem): Promise<void> {
    const channelId = channel.value?.id;
    const overrideId = row?.override_model?.id;
    if (!channelId || !overrideId) {
      return;
    }

    restoringId.value = overrideId;
    try {
      await api.restoreChannelModelInfo(channelId, overrideId);
      await loadRows();
    } finally {
      restoringId.value = "";
    }
  }

  /** 关闭定价弹窗：取消在途加载，防止旧响应回填已关闭的界面。 */
  function close(): void {
    guard.next();
    scope.abort();
    visible.value = false;
    loading.value = false;
  }

  function dispose(): void {
    active = false;
    close();
  }

  if (getCurrentScope()) {
    onScopeDispose(dispose);
  }

  return {
    visible,
    editorVisible,
    loading,
    saving,
    restoringId,
    rows,
    channel,
    catalogText,
    draft,
    providers,
    editorDirty,
    channelPricingRowKey,
    open,
    loadRows,
    openEditor,
    resetEditorDirty,
    closeEditor,
    save,
    restore,
    close,
    dispose
  };
}

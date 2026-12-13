import { computed, reactive, ref } from "vue";
import { downloadJson } from "@/shared/utils/download";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import {
  batchUpdateChannels,
  bulkImportChannels,
  createChannel,
  deleteChannel,
  getChannel,
  listChannels,
  resetChannelHealth,
  updateChannel,
  type Channel,
  type ChannelBatchUpdatePayload,
  type ChannelSavePayload
} from "../api/channels";
import { reorderChannelAfterToggle, replaceChannelInCurrentPosition } from "../state/channelOrdering.js";
import {
  buildBulkChannelPatch,
  buildBulkEditDraft,
  createBulkEditDraft,
  createBulkEditFields,
  isBulkEditDirty,
  type BulkEditDraft,
  type BulkEditFields
} from "../state/channelBulkEdit";
import { buildChannelExportPayload, parseChannelImportContent } from "../state/channelImport";
import { applyChannelRuntimePayload } from "../state/channelRuntime";
import { uniqueStringList } from "../state/channelValues";

/** 可注入的领域 API（测试用；生产默认使用 ../api/channels）。 */
export interface ChannelListApi {
  listChannels: typeof listChannels;
  getChannel: typeof getChannel;
  createChannel: typeof createChannel;
  updateChannel: typeof updateChannel;
  batchUpdateChannels: typeof batchUpdateChannels;
  deleteChannel: typeof deleteChannel;
  bulkImportChannels: typeof bulkImportChannels;
  resetChannelHealth: typeof resetChannelHealth;
}

export interface UseChannelListOptions {
  api?: Partial<ChannelListApi>;
  /** 渠道列表被替换/重新排序后回调（页面据此重新对齐表格选中项）。 */
  onChannelsChanged?: () => void;
}

const defaultApi: ChannelListApi = {
  listChannels,
  getChannel,
  createChannel,
  updateChannel,
  batchUpdateChannels,
  deleteChannel,
  bulkImportChannels,
  resetChannelHealth
};

/**
 * 渠道列表的组合式逻辑：加载、保存、启停/排序、单条刷新、删除、重置健康状态、
 * 导入导出与批量编辑。
 *
 * 约定：只负责领域数据与请求，不弹提示；成功/失败提示由页面负责，
 * 这样纯数据逻辑可以在不依赖 Element Plus 的情况下测试。
 */
export function useChannelList(options: UseChannelListOptions = {}) {
  const api: ChannelListApi = { ...defaultApi, ...options.api };
  const channels = ref<Channel[]>([]);
  const loading = ref(false);
  const saveLoading = ref(false);
  const bulkEditVisible = ref(false);
  const bulkEditSaving = ref(false);
  const bulkEditFields = reactive(createBulkEditFields());
  const bulkEditDraft = reactive(createBulkEditDraft());
  /** 批量编辑弹窗的未保存修改：只要勾选了任意字段即为脏。 */
  const bulkEditDirty = computed(() => isBulkEditDirty(bulkEditFields));
  const toggleSavingKeys = reactive(new Set<string>());
  const resetHealthLoadingId = ref("");
  const importInput = ref<HTMLInputElement | null>(null);

  let active = true;
  const listScope = createRequestScope();
  const loadGuard = createGenerationGuard();

  function notifyChannelsChanged(): void {
    options.onChannelsChanged?.();
  }

  function replaceChannels(next: Channel[]): void {
    channels.value = next;
    notifyChannelsChanged();
  }

  function extractServerChannels(data: unknown): Channel[] | null {
    if (!data || typeof data !== "object") return null;
    const candidate = (data as { channels?: unknown }).channels;
    return Array.isArray(candidate) ? (candidate as Channel[]) : null;
  }

  /** 加载渠道列表；被更新的请求取代时旧响应直接丢弃。 */
  async function loadChannels(): Promise<Channel[]> {
    const generation = loadGuard.next();
    const signal = listScope.begin();
    loading.value = true;
    try {
      const data = await api.listChannels(signal);
      if (!active || !loadGuard.isCurrent(generation)) return channels.value;
      replaceChannels(Array.isArray(data?.channels) ? data.channels : []);
      return channels.value;
    } catch (error) {
      if (!active || !loadGuard.isCurrent(generation) || isAbortError(error)) return channels.value;
      throw error;
    } finally {
      if (loadGuard.isCurrent(generation)) loading.value = false;
    }
  }

  /** 保存单个渠道（POST 新建 / PUT 更新）；响应里带列表时同步已提交数据。 */
  async function persistChannel(
    payload: ChannelSavePayload,
    method: "POST" | "PUT" = "POST"
  ): Promise<void> {
    const channelId = payload?.id ? `/${payload.id}` : "";
    if (method !== "POST" && !channelId) {
      throw new Error("渠道 id 不存在");
    }
    const data = method === "POST"
      ? await api.createChannel(payload)
      : await api.updateChannel(payload.id, payload);
    const serverChannels = extractServerChannels(data);
    if (serverChannels) replaceChannels(serverChannels);
    notifyChannelsChanged();
  }

  /** 保存渠道并维护保存 loading（不负责刷新列表与提示）。 */
  async function saveChannel(
    payload: ChannelSavePayload,
    method: "POST" | "PUT" = "POST"
  ): Promise<void> {
    saveLoading.value = true;
    try {
      await persistChannel(payload, method);
    } finally {
      saveLoading.value = false;
    }
  }

  /** 删除渠道（不负责刷新列表与提示）。 */
  async function deleteChannelById(channelId: string): Promise<void> {
    const index = channels.value.findIndex((channel) => channel.id === channelId);
    if (index < 0) {
      throw new Error("渠道 id 不存在");
    }

    await api.deleteChannel(channelId);
  }

  /** 单条刷新渠道（保持当前排序位置）。 */
  async function refreshSingleChannel(channelId: string): Promise<void> {
    if (!channelId) {
      return;
    }

    const data = await api.getChannel(channelId);
    if (!data?.id) {
      return;
    }

    replaceChannels(replaceChannelInCurrentPosition(channels.value, data) as Channel[]);
  }

  function channelToggleKey(channel: Channel | null | undefined, index: number): string {
    return channel?.id || `index:${index}`;
  }

  function isToggleSaving(channel: Channel | null | undefined, index: number): boolean {
    return toggleSavingKeys.has(channelToggleKey(channel, index));
  }

  /**
   * 启停渠道：先按后端排序规则局部移动（乐观更新），PUT 成功后单条刷新，
   * 失败回滚列表。
   */
  async function toggleChannelEnabled(
    channel: Channel,
    index: number,
    enabled: string | number | boolean
  ): Promise<boolean> {
    const key = channelToggleKey(channel, index);
    if (toggleSavingKeys.has(key)) {
      return enabled === true;
    }

    toggleSavingKeys.add(key);
    const nextEnabled = enabled === true;
    const previousChannels = channels.value;
    channels.value = reorderChannelAfterToggle(previousChannels, channel?.id, nextEnabled) as Channel[];
    notifyChannelsChanged();
    try {
      await persistChannel({ ...channel, enabled: nextEnabled }, "PUT");
      // PUT 已刷新 UpdatedAt 并失效渠道缓存，单条 GET 拿到的就是最新配置与健康状态。
      await refreshSingleChannel(channel?.id);
      return nextEnabled;
    } catch (error) {
      channels.value = previousChannels;
      notifyChannelsChanged();
      throw error;
    } finally {
      toggleSavingKeys.delete(key);
    }
  }

  /** 重置渠道熔断/降级状态。 */
  async function resetChannelHealthById(channelId: string): Promise<void> {
    resetHealthLoadingId.value = channelId;
    try {
      await api.resetChannelHealth(channelId);
    } finally {
      resetHealthLoadingId.value = "";
    }
  }

  /** 重置批量编辑草稿（正常关闭/提交成功后调用）。 */
  function resetBulkEdit(): void {
    Object.assign(bulkEditFields, createBulkEditFields());
    Object.assign(bulkEditDraft, createBulkEditDraft());
  }

  /** 打开批量编辑并预填所选渠道的公共值。 */
  function openBulkEdit(selectedChannels: Channel[]): void {
    resetBulkEdit();
    Object.assign(bulkEditDraft, buildBulkEditDraft(selectedChannels));
    bulkEditVisible.value = true;
  }

  /** 提交批量编辑；返回本次更新的渠道数量（不负责刷新列表与提示）。 */
  async function applyBulkChannelEdit(selectedChannels: Channel[]): Promise<number> {
    bulkEditSaving.value = true;
    try {
      const patch = buildBulkChannelPatch(bulkEditFields, bulkEditDraft);
      const channelIds = uniqueStringList(selectedChannels.map((channel) => channel.id)).filter(Boolean);
      if (channelIds.length === 0) {
        throw new Error("请选择有效渠道");
      }

      const payload: ChannelBatchUpdatePayload = { channel_ids: channelIds, patch };
      const data = await api.batchUpdateChannels(payload);
      const serverChannels = extractServerChannels(data);
      if (serverChannels) replaceChannels(serverChannels);
      // 提交成功即视为草稿已消费，立即复位脏状态；页面随后关闭弹窗。
      resetBulkEdit();
      return channelIds.length;
    } finally {
      bulkEditSaving.value = false;
    }
  }

  /** 导出当前渠道配置为 JSON 文件。 */
  function exportChannels(): void {
    downloadJson(`channels-${Date.now()}.json`, buildChannelExportPayload(channels.value));
  }

  /** 触发隐藏的文件选择框。 */
  function triggerImport(): void {
    importInput.value?.click();
  }

  /** 解析并导入渠道文件；解析失败抛错，由页面展示 message。 */
  async function importChannelsFromFile(file: File): Promise<void> {
    const text = await file.text();
    const parsed = parseChannelImportContent(text);
    if (!parsed.ok) {
      throw new Error(parsed.message);
    }
    await api.bulkImportChannels(parsed.channels);
  }

  /** 应用 SSE 运行时快照（只覆盖运行时字段，不改排序）。 */
  function applyRuntimePayload(payload: unknown): void {
    channels.value = applyChannelRuntimePayload(channels.value, payload);
  }

  /** 离开页面：取消在途列表请求，后续响应不再落地。 */
  function dispose(): void {
    active = false;
    loadGuard.next();
    listScope.abort();
  }

  return {
    channels,
    loading,
    saveLoading,
    bulkEditVisible,
    bulkEditSaving,
    bulkEditFields,
    bulkEditDraft,
    bulkEditDirty,
    toggleSavingKeys,
    resetHealthLoadingId,
    importInput,
    loadChannels,
    saveChannel,
    deleteChannelById,
    refreshSingleChannel,
    toggleChannelEnabled,
    isToggleSaving,
    resetChannelHealthById,
    openBulkEdit,
    resetBulkEdit,
    applyBulkChannelEdit,
    exportChannels,
    triggerImport,
    importChannelsFromFile,
    applyRuntimePayload,
    dispose
  };
}

export type { BulkEditDraft, BulkEditFields };

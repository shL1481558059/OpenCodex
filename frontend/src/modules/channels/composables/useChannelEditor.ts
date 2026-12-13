import { computed, reactive, ref, type Ref } from "vue";
import { confirmDiscardDraft } from "@/shared/composables/useUnsavedChanges";
import type { Channel, ChannelSavePayload } from "../api/channels";
import { applyChannelTypeContract } from "../state/channelImagesState.js";
import {
  buildChannelFromDraft,
  createCompatTexts,
  defaultChannel,
  handleChannelTypeChange as applyDraftChannelTypeContract,
  toChannelDraft,
  validateChannelDraft,
} from "../state/channelDraft";
import { createEditSnapshot, isEditSnapshotDirty, type EditSnapshot } from "../state/channelEditSnapshot";
import { formatJson, nextChannelPriority } from "../state/channelValues";

export interface UseChannelEditorOptions {
  channels: Ref<Channel[]>;
  persist: (payload: ChannelSavePayload, method: "POST" | "PUT") => Promise<void>;
}

/** 编辑生命周期持有唯一草稿；列表持久化、页面提示与刷新继续各归原层。 */
export function useChannelEditor(options: UseChannelEditorOptions) {
  const visible = ref(false);
  const editingIndex = ref(-1);
  const draft = reactive(defaultChannel());
  const headersText = ref("{}");
  const compatTexts = reactive(createCompatTexts());
  const snapshot = ref<EditSnapshot>(null);
  const saving = ref(false);
  let editGeneration = 0;
  const dirty = computed(() => isEditSnapshotDirty(snapshot.value, {
    draft,
    compat: compatTexts,
    headers: headersText.value,
  }));

  function resetSnapshot(): void {
    snapshot.value = createEditSnapshot({ draft, compat: compatTexts, headers: headersText.value });
  }

  function handleTypeChange(): void {
    applyDraftChannelTypeContract(draft, compatTexts);
  }

  function open(channel: Channel | null = null, index = -1): void {
    editGeneration += 1;
    editingIndex.value = index;
    const source = channel || defaultChannel(nextChannelPriority(options.channels.value));
    Object.assign(draft, toChannelDraft(source));
    headersText.value = formatJson(source.headers || {});
    Object.assign(compatTexts, createCompatTexts(source.compat || {}));
    applyChannelTypeContract(draft, compatTexts);
    // 先完成原归一化和类型契约，再记录打开时快照。
    resetSnapshot();
    visible.value = true;
  }

  function close(): void {
    editGeneration += 1;
    resetSnapshot();
    visible.value = false;
  }

  async function requestClose(): Promise<void> {
    if (saving.value) return;
    const generation = editGeneration;
    if (dirty.value && !(await confirmDiscardDraft())) return;
    if (saving.value || generation !== editGeneration) return;
    close();
  }

  function beforeClose(done: () => void): void {
    if (saving.value) return;
    const generation = editGeneration;
    if (!dirty.value) {
      close();
      done();
      return;
    }
    void confirmDiscardDraft().then((discard) => {
      if (!discard || saving.value || generation !== editGeneration) return;
      close();
      done();
    });
  }

  function validate(): string | null {
    return validateChannelDraft(draft);
  }

  /** 调用方沿原入口先校验；构建/持久化失败保持草稿，成功才关闭。 */
  async function save(): Promise<void> {
    if (saving.value) return;
    const payload = buildChannelFromDraft(draft, compatTexts, headersText.value);
    const generation = editGeneration;
    saving.value = true;
    try {
      await options.persist(payload, editingIndex.value === -1 ? "POST" : "PUT");
      if (generation === editGeneration) close();
    } finally {
      saving.value = false;
    }
  }

  function copy(channel: Channel): void {
    const id = `${channel.id || "channel"}-copy-${Date.now()}`;
    const cloned: Channel = JSON.parse(JSON.stringify(channel));
    cloned.id = id;
    open(cloned, -1);
  }

  return {
    visible,
    editingIndex,
    draft,
    headersText,
    compatTexts,
    dirty,
    saving,
    open,
    close,
    requestClose,
    beforeClose,
    handleTypeChange,
    validate,
    save,
    copy,
  };
}

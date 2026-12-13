import { computed, ref } from "vue";
import { bindDirtyBeforeClose, confirmDiscardDraft } from "@/shared/composables/useUnsavedChanges";
import type { ChannelModelMapping } from "../api/channels";
import type { ChannelDraft } from "../state/channelDraft";

export interface ChannelModelMappingOptions {
  draft: ChannelDraft;
  onInvalidLine: (line: string) => void;
}

/** 批量文本借用原模型数组；只有相对打开时文本变化才属于本弹窗草稿。 */
export function useChannelModelMapping(options: ChannelModelMappingOptions) {
  const visible = ref(false);
  const text = ref("");
  const snapshot = ref<string | null>(null);
  const dirty = computed(() => snapshot.value !== null && text.value !== snapshot.value);

  function open(): void {
    text.value = options.draft.models
      .filter(model => model.model)
      .map(model => `${model.model},${model.upstream_model || model.model}`)
      .join("\n");
    snapshot.value = text.value;
    visible.value = true;
  }

  function close(): void {
    snapshot.value = null;
    visible.value = false;
  }

  async function requestClose(): Promise<void> {
    if (dirty.value && !(await confirmDiscardDraft())) return;
    close();
  }

  const beforeClose = bindDirtyBeforeClose(() => dirty.value, close);

  function apply(): number {
    const models: ChannelModelMapping[] = [];
    // 旧文本格式以首个逗号分隔，余下内容全部属于上游模型。
    for (const line of text.value.split("\n")) {
      const trimmed = line.trim();
      if (!trimmed) continue;
      const comma = trimmed.indexOf(",");
      if (comma === -1) {
        options.onInvalidLine(trimmed);
        continue;
      }
      const model = trimmed.slice(0, comma).trim();
      const upstream = trimmed.slice(comma + 1).trim();
      if (!model) continue;
      models.push({ model, upstream_model: upstream || model });
    }
    options.draft.models = models;
    close();
    return models.length;
  }

  return { visible, text, dirty, open, close, requestClose, beforeClose, apply };
}

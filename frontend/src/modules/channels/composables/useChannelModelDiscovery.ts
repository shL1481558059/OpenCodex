import { computed, nextTick, ref, type Ref } from "vue";
import type { CheckboxValueType } from "element-plus";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import { discoverChannelModels } from "../api/channels";
import { buildChannelFromDraft, buildChannelTestPayload, type ChannelDraft, type CompatTexts } from "../state/channelDraft";
import { defaultModelMapping, normalizeModels, uniqueStringList } from "../state/channelValues";

export interface DiscoveredModelRow {
  model: string;
  exists: boolean;
}

/** 只借用列表选择接口，表格的创建/销毁仍归展示组件。 */
export interface ChannelDiscoveryTable {
  clearSelection: () => void;
  toggleRowSelection: (row: DiscoveredModelRow, selected: boolean) => void;
}

export interface ChannelModelDiscoveryOptions {
  draft: ChannelDraft;
  compatTexts: CompatTexts;
  headersText: Ref<string>;
  table: Readonly<Ref<ChannelDiscoveryTable | null | undefined>>;
  api?: typeof discoverChannelModels;
  onEmpty: () => void;
  onError: (error: unknown) => void;
  onAdded: (count: number) => void;
}

/** 模型发现借用保存前草稿，提示回调和卸载释放时机继续由页面决定。 */
export function useChannelModelDiscovery(options: ChannelModelDiscoveryOptions) {
  const api = options.api ?? discoverChannelModels;
  const loading = ref(false);
  const visible = ref(false);
  const models = ref<string[]>([]);
  const selected = ref<string[]>([]);
  const scope = createRequestScope();
  const guard = createGenerationGuard();
  const existing = computed(() => {
    const names = new Set<string>();
    for (const item of normalizeModels(options.draft.models)) {
      if (item.model) names.add(item.model);
      if (item.upstream_model) names.add(item.upstream_model);
    }
    return names;
  });
  const rows = computed<DiscoveredModelRow[]>(() => models.value.map(model => ({
    model, exists: existing.value.has(model),
  })));

  function handleSelectionChange(next: DiscoveredModelRow[]): void {
    selected.value = next.map(row => row.model);
  }

  function isSelected(model: string): boolean {
    return selected.value.includes(model);
  }

  function setSelection(row: DiscoveredModelRow, checked: CheckboxValueType): void {
    if (row.exists) return;
    if (checked) {
      selected.value = uniqueStringList([...selected.value, row.model]);
      return;
    }
    selected.value = selected.value.filter(model => model !== row.model);
  }

  function selectDefault(): void {
    const table = options.table.value;
    if (!table) {
      selected.value = rows.value.filter(row => !row.exists).map(row => row.model);
      return;
    }
    table.clearSelection();
    for (const row of rows.value) {
      if (!row.exists) table.toggleRowSelection(row, true);
    }
  }

  async function discover(): Promise<void> {
    const generation = guard.next();
    const signal = scope.begin();
    loading.value = true;
    models.value = [];
    selected.value = [];
    try {
      const channel = buildChannelFromDraft(options.draft, options.compatTexts, options.headersText.value);
      const payload = buildChannelTestPayload(channel);
      const data = await api(payload, signal);
      if (!guard.isCurrent(generation)) return;
      models.value = uniqueStringList(data?.models || []);
      if (models.value.length === 0) {
        options.onEmpty();
        return;
      }
      visible.value = true;
      await nextTick();
      selectDefault();
    } catch (error) {
      if (!guard.isCurrent(generation) || isAbortError(error)) return;
      options.onError(error);
    } finally {
      if (guard.isCurrent(generation)) loading.value = false;
    }
  }

  function addSelected(): void {
    let count = 0;
    for (const model of selected.value) {
      if (!existing.value.has(model)) {
        options.draft.models.push(defaultModelMapping(model));
        count += 1;
      }
    }
    if (count > 0) options.onAdded(count);
    visible.value = false;
    selected.value = [];
  }

  /** 页面在原卸载位置调用，不改隐藏弹窗或请求结束后的 UI 状态。 */
  function dispose(): void {
    scope.abort();
    guard.next();
  }

  return { loading, visible, rows, selected, discover, addSelected, handleSelectionChange, isSelected, setSelection, dispose };
}

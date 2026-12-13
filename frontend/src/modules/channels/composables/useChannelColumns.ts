import { computed, ref, watch, type Ref } from "vue";
import {
  CHANNEL_COLUMN_DEFINITIONS,
  CHANNEL_COLUMNS_STORAGE_KEY,
  DEFAULT_CHANNEL_COLUMN_KEYS,
  isChannelColumnVisible,
} from "../state/channelColumns";

export function useChannelColumns(options: {
  isSuperadmin: Ref<boolean>;
  isSmallDesktop: Ref<boolean>;
}) {
  const visibleChannelColumnKeys = ref(loadSavedChannelColumns());

  function loadSavedChannelColumns(): string[] {
    try {
      const saved = localStorage.getItem(CHANNEL_COLUMNS_STORAGE_KEY);
      if (saved) {
        const parsed = JSON.parse(saved);
        if (Array.isArray(parsed)) return parsed;
      }
    } catch {
      // 保留原持久化边界：不可读取的设置使用默认列，不修复存储内容。
    }
    return DEFAULT_CHANNEL_COLUMN_KEYS.slice();
  }

  watch(visibleChannelColumnKeys, (keys) => {
    try {
      localStorage.setItem(CHANNEL_COLUMNS_STORAGE_KEY, JSON.stringify(keys));
    } catch {
      // 存储不可写不影响当前页面的列选择，与原页面行为一致。
    }
  }, { deep: true });

  const availableChannelColumns = computed(() =>
    CHANNEL_COLUMN_DEFINITIONS.filter(column => !column.superadminOnly || options.isSuperadmin.value)
  );

  function isColumnVisible(key: string): boolean {
    return isChannelColumnVisible(key, visibleChannelColumnKeys.value, options.isSmallDesktop.value);
  }

  function resetChannelColumns(): void {
    visibleChannelColumnKeys.value = DEFAULT_CHANNEL_COLUMN_KEYS.slice();
  }

  return {
    visibleChannelColumnKeys,
    availableChannelColumns,
    isColumnVisible,
    resetChannelColumns,
  };
}

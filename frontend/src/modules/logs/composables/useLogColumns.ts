/**
 * 日志列设置（显示列 / 列顺序）。纯 UI 状态，仅复用 state/logColumns 的规则函数。
 */

import { computed, ref, type ComputedRef, type Ref } from "vue";
import {
  DEFAULT_LOG_COLUMN_KEYS,
  LOG_COLUMN_DEFINITIONS,
  LOG_COLUMN_KEYS,
  moveColumnOrder,
  orderLogColumns
} from "../state/logColumns";

export interface LogColumnsState {
  columnOrder: Ref<string[]>;
  visibleKeys: Ref<string[]>;
  orderedColumns: ComputedRef<ReturnType<typeof orderLogColumns>>;
  visibleColumns: ComputedRef<ReturnType<typeof orderLogColumns>>;
  move: (index: number, direction: number) => void;
  reset: () => void;
}

export function useLogColumns(): LogColumnsState {
  const columnOrder = ref<string[]>(LOG_COLUMN_KEYS.slice());
  const visibleKeys = ref<string[]>(DEFAULT_LOG_COLUMN_KEYS.slice());
  const orderedColumns = computed(() => orderLogColumns(columnOrder.value));
  const visibleColumns = computed(() =>
    orderedColumns.value.filter((column) => visibleKeys.value.includes(column.key))
  );

  function move(index: number, direction: number): void {
    columnOrder.value = moveColumnOrder(columnOrder.value, index, direction);
  }

  function reset(): void {
    columnOrder.value = LOG_COLUMN_DEFINITIONS.map((column) => column.key);
    visibleKeys.value = DEFAULT_LOG_COLUMN_KEYS.slice();
  }

  return { columnOrder, visibleKeys, orderedColumns, visibleColumns, move, reset };
}

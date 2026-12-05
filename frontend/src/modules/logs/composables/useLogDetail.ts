/**
 * 日志详情弹窗的加载状态机。
 *
 * 详情请求可被下一次点击/关闭弹窗/卸载替代：用请求作用域取消 + 代次守卫，
 * 防止「取消不生效但响应已到」把旧日志写进新打开的弹窗。
 */

import { ref, type Ref } from "vue";
import { getLogDetail, type LogDetailRecord } from "../api/logs";
import { createGenerationGuard, createRequestScope } from "@/shared/utils/async";
import { toErrorMessage } from "@/shared/http/client";

export interface LogDetailState {
  visible: Ref<boolean>;
  loading: Ref<boolean>;
  error: Ref<string>;
  selected: Ref<LogDetailRecord | null>;
  open: (row: { id?: string | null } | null | undefined) => Promise<void>;
  openById: (id: string | number) => Promise<void>;
  reset: () => void;
  /** 关闭弹窗：取消在途请求并清空状态。 */
  close: () => void;
  dispose: () => void;
}

export function useLogDetail(): LogDetailState {
  const visible = ref(false);
  const loading = ref(false);
  const error = ref("");
  const selected = ref<LogDetailRecord | null>(null);
  const scope = createRequestScope();
  const guard = createGenerationGuard();

  async function load(id: string | number | null | undefined): Promise<void> {
    const generation = guard.next();
    const signal = scope.begin();
    visible.value = true;
    loading.value = true;
    error.value = "";
    selected.value = null;
    try {
      if (id === null || id === undefined || id === "") throw new Error("日志缺少详情 ID");
      const detail = await getLogDetail(id, signal);
      if (!guard.isCurrent(generation) || signal.aborted) return;
      selected.value = detail ?? null;
    } catch (caught) {
      if (!guard.isCurrent(generation)) return;
      error.value = toErrorMessage(caught);
    } finally {
      if (guard.isCurrent(generation)) loading.value = false;
    }
  }

  function reset(): void {
    guard.next();
    scope.abort();
    selected.value = null;
    error.value = "";
    loading.value = false;
  }

  function close(): void {
    reset();
    visible.value = false;
  }

  return {
    visible,
    loading,
    error,
    selected,
    open: (row) => load(row?.id),
    openById: (id) => load(id),
    reset,
    close,
    dispose: () => {
      reset();
      visible.value = false;
    }
  };
}

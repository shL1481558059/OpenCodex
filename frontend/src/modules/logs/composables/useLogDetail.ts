/**
 * 日志详情弹窗的加载状态机。
 *
 * 详情请求可被下一次点击/关闭弹窗/卸载替代：用请求作用域取消 + 代次守卫，
 * 防止「取消不生效但响应已到」把旧日志写进新打开的弹窗。
 */

import { ref, type Ref } from "vue";
import {
  getLogDetail,
  getLogDetailContent,
  type LogDetailContentType,
  type LogDetailRecord,
} from "../api/logs";
import { createGenerationGuard, createRequestScope } from "@/shared/utils/async";
import { toErrorMessage } from "@/shared/http/client";

export interface LogDetailState {
  visible: Ref<boolean>;
  loading: Ref<boolean>;
  error: Ref<string>;
  selected: Ref<LogDetailRecord | null>;
  activeContentType: Ref<LogDetailContentType>;
  content: Ref<string | null>;
  contentType: Ref<LogDetailContentType | null>;
  contentLoading: Ref<boolean>;
  contentError: Ref<string>;
  open: (row: { id?: string | null } | null | undefined) => Promise<void>;
  openById: (id: string | number) => Promise<void>;
  loadContent: (type: LogDetailContentType) => Promise<void>;
  retryContent: () => Promise<void>;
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
  const defaultContentType: LogDetailContentType = "request_headers";
  const activeContentType = ref<LogDetailContentType>(defaultContentType);
  const content = ref<string | null>(null);
  const contentType = ref<LogDetailContentType | null>(null);
  const contentLoading = ref(false);
  const contentError = ref("");
  const contentCache = new Map<string, Partial<Record<LogDetailContentType, string | null>>>();
  const scope = createRequestScope();
  const guard = createGenerationGuard();
  const contentScope = createRequestScope();
  const contentGuard = createGenerationGuard();

  async function loadContent(type: LogDetailContentType): Promise<void> {
    const id = selected.value?.id;
    if (id === null || id === undefined || id === "") return;

    activeContentType.value = type;
    const generation = contentGuard.next();
    const signal = contentScope.begin();
    const cache = contentCache.get(String(id));
    if (cache && Object.prototype.hasOwnProperty.call(cache, type)) {
      content.value = cache[type] ?? null;
      contentType.value = type;
      contentLoading.value = false;
      contentError.value = "";
      return;
    }

    content.value = null;
    contentType.value = type;
    contentLoading.value = true;
    contentError.value = "";
    try {
      const result = await getLogDetailContent(id, type, signal);
      if (!contentGuard.isCurrent(generation) || signal.aborted || selected.value?.id !== id) return;
      content.value = result?.content ?? null;
      contentType.value = type;
      const nextCache = contentCache.get(String(id)) ?? {};
      nextCache[type] = content.value;
      contentCache.set(String(id), nextCache);
    } catch (caught) {
      if (!contentGuard.isCurrent(generation)) return;
      contentError.value = toErrorMessage(caught);
    } finally {
      if (contentGuard.isCurrent(generation)) contentLoading.value = false;
    }
  }

  function retryContent(): Promise<void> {
    return loadContent(activeContentType.value);
  }

  async function load(id: string | number | null | undefined): Promise<void> {
    const generation = guard.next();
    const signal = scope.begin();
    contentGuard.next();
    contentScope.abort();
    contentCache.clear();
    visible.value = true;
    loading.value = true;
    error.value = "";
    selected.value = null;
    activeContentType.value = defaultContentType;
    content.value = null;
    contentType.value = null;
    contentLoading.value = false;
    contentError.value = "";
    try {
      if (id === null || id === undefined || id === "") throw new Error("日志缺少详情 ID");
      const detail = await getLogDetail(id, signal);
      if (!guard.isCurrent(generation) || signal.aborted) return;
      selected.value = detail ?? null;
      void loadContent(defaultContentType);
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
    contentGuard.next();
    contentScope.abort();
    contentCache.clear();
    selected.value = null;
    error.value = "";
    loading.value = false;
    activeContentType.value = defaultContentType;
    content.value = null;
    contentType.value = null;
    contentLoading.value = false;
    contentError.value = "";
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
    activeContentType,
    content,
    contentType,
    contentLoading,
    contentError,
    open: (row) => load(row?.id),
    openById: (id) => load(id),
    loadContent,
    retryContent,
    reset,
    close,
    dispose: () => {
      reset();
      visible.value = false;
    }
  };
}

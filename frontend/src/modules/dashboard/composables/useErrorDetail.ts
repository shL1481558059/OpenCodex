import { onScopeDispose, ref, shallowRef } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { isAbortError, toErrorMessage } from "@/shared/http/client";
import { createGenerationGuard, createRequestScope } from "@/shared/utils/async";
import { getErrorLogDetail } from "../api/errorDetail";
import type { LogDetailResponse } from "../types";

/**
 * 错误详情弹窗状态：请求可取消 + 代次守卫。
 *
 * 连续点击不同错误时，上一次请求会被 abort；即使响应已到，
 * 代次判断也会丢弃过期结果，不会覆盖当前详情。
 */
export function useErrorDetail() {
  const visible = ref(false);
  const loading = ref(false);
  const error = ref("");
  const detail = shallowRef<LogDetailResponse | null>(null);
  const requestScope = createRequestScope();
  const generation = createGenerationGuard();

  async function open(logId: string): Promise<void> {
    if (!logId) return;
    visible.value = true;
    loading.value = true;
    error.value = "";
    detail.value = null;

    const current = generation.next();
    const signal = requestScope.begin();
    try {
      const data = await getErrorLogDetail(logId, signal);
      if (!generation.isCurrent(current)) return;
      detail.value = data;
    } catch (caught) {
      if (!generation.isCurrent(current) || isAbortError(caught)) return;
      const message = toErrorMessage(caught) || "获取详情失败";
      error.value = message;
      ElMessage.error(message);
    } finally {
      if (generation.isCurrent(current)) loading.value = false;
    }
  }

  function reset(): void {
    generation.next();
    requestScope.abort();
    visible.value = false;
    loading.value = false;
    error.value = "";
    detail.value = null;
  }

  onScopeDispose(() => {
    requestScope.abort();
  });

  return { visible, loading, error, detail, open, reset };
}

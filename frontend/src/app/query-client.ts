import { QueryClient } from "@tanstack/vue-query";
import type { useSessionStore } from "@/modules/auth/stores/session";
import { HttpError } from "@/shared/http/client";

type SessionStore = ReturnType<typeof useSessionStore>;

function shouldRetry(failureCount: number, error: unknown): boolean {
  if (error instanceof HttpError) {
    if (error.isUnauthorized || error.isForbidden) return false;
    // 4xx 通常是请求本身有问题，重试没有意义；429 与 5xx 允许一次重试。
    if (error.status >= 400 && error.status < 500 && error.status !== 429) return false;
  }
  return failureCount < 1;
}

/**
 * 退出登录、会话失效或切换账号时清空 Query 缓存。
 *
 * 仅靠 queryKey 带身份作用域还不够：迟到响应仍可能写进旧 key；这里先取消
 * 在途请求再清空缓存，保证新账号不会看到上一账号的统计/列表数据。
 */
export function attachSessionQueryCacheReset(session: SessionStore, queryClient: QueryClient): () => void {
  return session.onReset(() => {
    void queryClient.cancelQueries();
    queryClient.clear();
  });
}

/** 服务端数据查询的统一默认策略：不因窗口聚焦抖动，有限重试。 */
export function createQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        retry: shouldRetry,
        staleTime: 30_000,
        refetchOnWindowFocus: false,
      },
      mutations: {
        retry: false,
      },
    },
  });
}

import { describe, expect, it, vi } from "vitest";
import { QueryClient } from "@tanstack/vue-query";
import { attachSessionQueryCacheReset } from "./query-client";
import type { dashboardStatsQueryKey } from "@/modules/dashboard/composables/useDashboardStats";

type QueryKey = ReturnType<typeof dashboardStatsQueryKey>;

function fakeSession() {
  const listeners = new Set<() => void>();
  return {
    onReset(listener: () => void) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    triggerReset() {
      for (const listener of listeners) listener();
    },
    listeners,
  };
}

describe("attachSessionQueryCacheReset", () => {
  it("会话重置时取消在途查询并清空缓存", () => {
    const queryClient = new QueryClient();
    const key: QueryKey = ["dashboard", "stats", "u1", { range: "1h" }] as QueryKey;
    queryClient.setQueryData(key, { summary: { request_count: 777 } });
    const cancel = vi.spyOn(queryClient, "cancelQueries").mockResolvedValue();

    const session = fakeSession();
    attachSessionQueryCacheReset(
      session as unknown as Parameters<typeof attachSessionQueryCacheReset>[0],
      queryClient,
    );

    session.triggerReset();

    expect(cancel).toHaveBeenCalledTimes(1);
    expect(queryClient.getQueryData(key)).toBeUndefined();
  });

  it("返回的解绑函数不再清理缓存", () => {
    const queryClient = new QueryClient();
    const key: QueryKey = ["dashboard", "stats", "u1", { range: "1h" }] as QueryKey;
    queryClient.setQueryData(key, {});
    const session = fakeSession();
    const detach = attachSessionQueryCacheReset(
      session as unknown as Parameters<typeof attachSessionQueryCacheReset>[0],
      queryClient,
    );
    detach();

    session.triggerReset();

    expect(queryClient.getQueryData(key)).toEqual({});
  });
});

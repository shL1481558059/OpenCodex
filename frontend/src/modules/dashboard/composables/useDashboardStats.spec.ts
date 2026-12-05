import { afterEach, describe, expect, it, vi } from "vitest";
import { computed, defineComponent, h } from "vue";
import { mount, flushPromises, type VueWrapper } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { QueryClient, VueQueryPlugin } from "@tanstack/vue-query";
import { useSessionStore } from "@/modules/auth/stores/session";
import { dashboardStatsQueryKey, useDashboardStats } from "./useDashboardStats";
import type { DashboardRangeState } from "../state/range";

const mocks = vi.hoisted(() => ({ getStats: vi.fn() }));

vi.mock("../api/stats", () => ({
  getStats: (...args: unknown[]) => mocks.getStats(...args),
}));

const RANGE: DashboardRangeState = { range: "1h", customStart: null, customEnd: null };
const ADMIN = { user_id: "u-admin", username: "admin", role: "superadmin", enabled: true };
const VIEWER = { user_id: "u-viewer", username: "viewer", role: "user", enabled: true };

function statsResponse(requestCount: number) {
  return {
    range: "1h",
    summary: { request_count: requestCount },
    points: [],
    model_distribution: [],
    error_distribution: [],
  };
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res) => {
    resolve = res;
  });
  return { promise, resolve };
}

const Host = defineComponent({
  setup() {
    const rangeState = computed(() => RANGE);
    const { stats } = useDashboardStats(rangeState);
    return () => h("div", { class: "stats-host" }, String(stats.value.summary.request_count));
  },
});

let wrapper: VueWrapper | null = null;

afterEach(() => {
  wrapper?.unmount();
  wrapper = null;
  vi.clearAllMocks();
});

describe("useDashboardStats 账号作用域", () => {
  it("queryKey 含账号作用域", () => {
    expect(dashboardStatsQueryKey("u1", { range: "1h" })).not.toEqual(
      dashboardStatsQueryKey("u2", { range: "1h" }),
    );
    expect(dashboardStatsQueryKey("u1", { range: "1h" })[2]).toBe("u1");
  });

  it("切换账号后旧账号缓存不会作为新账号数据展示", async () => {
    const queryClient = new QueryClient();
    mocks.getStats.mockResolvedValueOnce(statsResponse(777));
    const pinia = createPinia();
    setActivePinia(pinia);
    const session = useSessionStore();
    session.user = ADMIN as never;
    session.authenticated = true;

    wrapper = mount(Host, {
      global: { plugins: [pinia, [VueQueryPlugin, { queryClient }]] },
    });
    await flushPromises();
    expect(wrapper.get(".stats-host").text()).toBe("777");
    wrapper.unmount();
    wrapper = null;

    // 新账号的请求仍在等待时，不能显示上一账号的 777。
    const pending = deferred<unknown>();
    mocks.getStats.mockReturnValueOnce(pending.promise);
    session.user = VIEWER as never;
    session.authenticated = true;

    wrapper = mountHostWithPinia(pinia, queryClient);
    await flushPromises();
    expect(wrapper.get(".stats-host").text()).toBe("0");
    pending.resolve(statsResponse(3));
    await flushPromises();
    expect(wrapper.get(".stats-host").text()).toBe("3");
  });
});

function mountHostWithPinia(pinia: ReturnType<typeof createPinia>, queryClient: QueryClient) {
  return mount(Host, {
    global: { plugins: [pinia, [VueQueryPlugin, { queryClient }]] },
  });
}

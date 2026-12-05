import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { useSessionStore } from "./session";

interface MockResponse {
  status?: number;
  body: unknown;
}

function jsonResponse({ status = 200, body }: MockResponse): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "content-type": "application/json" },
  });
}

function envelope<T>(data: T): { succeeded: boolean; ErrorCode: number; ErrorMsg: string; Data: T } {
  return { succeeded: true, ErrorCode: 0, ErrorMsg: "", Data: data };
}

const SUPERADMIN = { user_id: "u1", username: "admin", role: "superadmin", enabled: true };
const VIEWER = { user_id: "u2", username: "viewer", role: "user", enabled: true };

function mockRoutes(handlers: Record<string, () => Response>) {
  vi.stubGlobal(
    "fetch",
    vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      for (const [suffix, handler] of Object.entries(handlers)) {
        if (url.endsWith(suffix)) return handler();
      }
      return jsonResponse({ body: envelope(null) });
    }),
  );
}

describe("session store", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
  });
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("初始化：无需 setup 且已登录时载入用户与权限", async () => {
    mockRoutes({
      "/setup/status": () => jsonResponse({ body: envelope({ setup_required: false, system_settings: { port: 18080 } }) }),
      "/session": () => jsonResponse({ body: envelope({ authenticated: true, user: SUPERADMIN }) }),
    });
    const store = useSessionStore();
    await store.init();
    expect(store.initialized).toBe(true);
    expect(store.needsSetup).toBe(false);
    expect(store.authenticated).toBe(true);
    expect(store.isSuperadmin).toBe(true);
    expect(store.initError).toBeNull();
  });

  it("初始化：需要 setup 时不调用 /session", async () => {
    mockRoutes({
      "/setup/status": () =>
        jsonResponse({
          body: envelope({ setup_required: true, system_settings: { access_mode: "lan", port: 19000 } }),
        }),
    });
    const store = useSessionStore();
    await store.init();
    expect(store.needsSetup).toBe(true);
    expect(store.setupSettings).toEqual({ access_mode: "lan", port: 19000 });
    expect(store.authenticated).toBe(false);
    expect(vi.mocked(fetch).mock.calls.some(([url]) => String(url).endsWith("/session"))).toBe(false);
  });

  it("初始化失败记录 initError 而不是抛出", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => jsonResponse({ status: 500, body: { ErrorCode: 500, ErrorMsg: "数据库不可用" } })),
    );
    const store = useSessionStore();
    await store.init();
    expect(store.initError).toBe("数据库不可用");
    expect(store.initialized).toBe(true);
  });

  it("init 幂等且并发共享同一 promise", async () => {
    mockRoutes({
      "/setup/status": () => jsonResponse({ body: envelope({ setup_required: false }) }),
      "/session": () => jsonResponse({ body: envelope({ authenticated: true, user: VIEWER }) }),
    });
    const store = useSessionStore();
    await Promise.all([store.init(), store.init(), store.init()]);
    const setupCalls = vi.mocked(fetch).mock.calls.filter(([url]) => String(url).endsWith("/setup/status"));
    expect(setupCalls).toHaveLength(1);
    expect(store.isSuperadmin).toBe(false);
  });

  it("登录成功更新会话；退出后清空", async () => {
    mockRoutes({
      "/login": () => jsonResponse({ body: envelope({ authenticated: true, user: SUPERADMIN }) }),
      "/logout": () => jsonResponse({ body: envelope(null) }),
    });
    const store = useSessionStore();
    await store.login("admin", "change-me");
    expect(store.authenticated).toBe(true);
    expect(store.isSuperadmin).toBe(true);
    await store.logout();
    expect(store.authenticated).toBe(false);
    expect(store.user).toBeNull();
  });

  it("完成初始化后进入已登录状态", async () => {
    mockRoutes({
      "/setup": () =>
        jsonResponse({
          body: envelope({
            session: { authenticated: true, user: SUPERADMIN },
            system_settings: { access_mode: "localhost", port: 18080 },
            model_catalog_sync: { status: "completed", result: { models: { created: 3 } } },
          }),
        }),
    });
    const store = useSessionStore();
    store.needsSetup = true;
    const data = await store.completeSetup({
      username: "admin",
      password: "x",
      system_settings: { access_mode: "localhost", port: 18080 },
    });
    expect(data.model_catalog_sync?.status).toBe("completed");
    expect(store.needsSetup).toBe(false);
    expect(store.isSuperadmin).toBe(true);
  });

  it("退出登录触发缓存清理监听并重置账号作用域", async () => {
    mockRoutes({
      "/logout": () => jsonResponse({ body: envelope(null) }),
    });
    const store = useSessionStore();
    store.user = SUPERADMIN;
    store.authenticated = true;
    const listener = vi.fn();
    store.onReset(listener);
    expect(store.queryScopeKey).toBe("u1");

    await store.logout();

    expect(listener).toHaveBeenCalledTimes(1);
    expect(store.queryScopeKey).toBe("anonymous");
  });

  it("401 会话失效触发缓存清理监听", async () => {
    mockRoutes({
      "/session": () =>
        jsonResponse({ status: 401, body: { succeeded: false, ErrorCode: 401, ErrorMsg: "未登录" } }),
    });
    const store = useSessionStore();
    store.user = SUPERADMIN;
    store.authenticated = true;
    const listener = vi.fn();
    store.onReset(listener);

    await store.refreshSession();

    expect(listener).toHaveBeenCalledTimes(1);
    expect(store.authenticated).toBe(false);
  });

  it("切换账号时触发缓存清理监听", async () => {
    mockRoutes({
      "/login": () => jsonResponse({ body: envelope({ authenticated: true, user: VIEWER }) }),
    });
    const store = useSessionStore();
    store.user = SUPERADMIN;
    store.authenticated = true;
    const listener = vi.fn();
    store.onReset(listener);

    await store.login("viewer", "change-me");

    expect(listener).toHaveBeenCalledTimes(1);
    expect(store.queryScopeKey).toBe("u2");
  });

  it("同一账号刷新会话不触发清理", async () => {
    mockRoutes({
      "/session": () => jsonResponse({ body: envelope({ authenticated: true, user: SUPERADMIN }) }),
    });
    const store = useSessionStore();
    store.user = SUPERADMIN;
    store.authenticated = true;
    const listener = vi.fn();
    store.onReset(listener);

    await store.refreshSession();

    expect(listener).not.toHaveBeenCalled();
  });

  it("refreshSession 遇到 401 时清空登录态", async () => {
    mockRoutes({
      "/session": () =>
        jsonResponse({ status: 401, body: { succeeded: false, ErrorCode: 401, ErrorMsg: "未登录" } }),
    });
    const store = useSessionStore();
    store.user = SUPERADMIN;
    store.authenticated = true;
    await store.refreshSession();
    expect(store.authenticated).toBe(false);
    expect(store.user).toBeNull();
  });
});

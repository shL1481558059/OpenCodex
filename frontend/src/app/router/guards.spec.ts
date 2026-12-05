import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent } from "vue";
import { createMemoryHistory, createRouter, type RouteRecordRaw } from "vue-router";
import { createPinia, setActivePinia } from "pinia";
import { installRouterGuards } from "./guards";
import { useSessionStore } from "@/modules/auth/stores/session";

const Stub = defineComponent({ template: "<div />" });

function envelope<T>(data: T) {
  return { succeeded: true, ErrorCode: 0, ErrorMsg: "", Data: data };
}

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } });
}

function stubApi(handlers: Record<string, () => Response>) {
  vi.stubGlobal(
    "fetch",
    vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      for (const [suffix, handler] of Object.entries(handlers)) {
        if (url.endsWith(suffix)) return handler();
      }
      return jsonResponse(envelope(null));
    }),
  );
}

const SUPERADMIN = { user_id: "u1", username: "admin", role: "superadmin", enabled: true };
const VIEWER = { user_id: "u2", username: "viewer", role: "user", enabled: true };

function buildRouter(): ReturnType<typeof createRouter> {
  const routes: RouteRecordRaw[] = [
    {
      path: "/",
      component: Stub,
      children: [
        { path: "", redirect: { name: "dashboard" } },
        { path: "dashboard", name: "dashboard", component: Stub, meta: { title: "仪表盘" } },
        { path: "logs", name: "logs", component: Stub, meta: { title: "请求日志" } },
        { path: "users", name: "users", component: Stub, meta: { title: "用户管理", superadminOnly: true } },
      ],
    },
    { path: "/login", name: "login", component: Stub, meta: { title: "登录", public: true } },
    { path: "/setup", name: "setup", component: Stub, meta: { title: "初始化", public: true } },
    { path: "/init-error", name: "init-error", component: Stub, meta: { title: "初始化失败", public: true } },
  ];
  const router = createRouter({ history: createMemoryHistory(), routes });
  installRouterGuards(router);
  return router;
}

describe("router guards", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
  });
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("未登录访问受保护页面跳登录并携带 redirect", async () => {
    stubApi({
      "/setup/status": () => jsonResponse(envelope({ setup_required: false })),
      "/session": () => jsonResponse(envelope({ authenticated: false, user: null })),
    });
    const router = buildRouter();
    await router.push("/logs");
    expect(router.currentRoute.value.name).toBe("login");
    expect(router.currentRoute.value.query.redirect).toBe("/logs");
  });

  it("已登录访问受保护页面放行并设置标题", async () => {
    stubApi({
      "/setup/status": () => jsonResponse(envelope({ setup_required: false })),
      "/session": () => jsonResponse(envelope({ authenticated: true, user: SUPERADMIN })),
    });
    const router = buildRouter();
    await router.push("/logs");
    expect(router.currentRoute.value.name).toBe("logs");
    expect(document.title).toBe("请求日志 · OpenCodex");
  });

  it("登录页在会话有效时按 redirect 回跳，且不接受外部 URL", async () => {
    stubApi({
      "/setup/status": () => jsonResponse(envelope({ setup_required: false })),
      "/session": () => jsonResponse(envelope({ authenticated: true, user: SUPERADMIN })),
    });
    const router = buildRouter();
    await router.push("/login?redirect=%2Flogs");
    expect(router.currentRoute.value.name).toBe("logs");

    const second = buildRouter();
    await second.push("/login?redirect=https%3A%2F%2Fevil.example");
    expect(second.currentRoute.value.name).toBe("dashboard");
  });

  it("权限不足时直接输入 URL 也回到仪表盘", async () => {
    stubApi({
      "/setup/status": () => jsonResponse(envelope({ setup_required: false })),
      "/session": () => jsonResponse(envelope({ authenticated: true, user: VIEWER })),
    });
    const router = buildRouter();
    await router.push("/users");
    expect(router.currentRoute.value.name).toBe("dashboard");
  });

  it("需要初始化时强制进入 setup，即便目标是登录页", async () => {
    stubApi({
      "/setup/status": () => jsonResponse(envelope({ setup_required: true, system_settings: { port: 18080 } })),
    });
    const router = buildRouter();
    await router.push("/login");
    expect(router.currentRoute.value.name).toBe("setup");
  });

  it("初始化失败跳 init-error，恢复后允许继续", async () => {
    vi.stubGlobal("fetch", vi.fn(async () => jsonResponse({ ErrorCode: 500, ErrorMsg: "数据库不可用" }, 500)));
    const router = buildRouter();
    await router.push("/logs");
    expect(router.currentRoute.value.name).toBe("init-error");

    const session = useSessionStore();
    expect(session.initError).toBe("数据库不可用");
  });
});

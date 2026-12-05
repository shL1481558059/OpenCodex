import type { Router } from "vue-router";
import { useSessionStore } from "@/modules/auth/stores/session";
import { normalizeInternalPath } from "./url";

/**
 * 全局路由守卫：把初始化、setup、登录态和权限收敛到唯一入口。
 *
 * 权限不再由页面内部 props 判断，而是由 `meta.superadminOnly` + store 决定，
 * 这样直接输入 URL 与点击菜单的行为一致。
 */
export function installRouterGuards(router: Router): void {
  router.beforeEach(async (to) => {
    const session = useSessionStore();
    await session.init();

    if (session.initError && to.name !== "init-error") {
      return { name: "init-error", replace: true };
    }

    if (to.meta.public) {
      if (to.name === "init-error") {
        if (!session.initError) {
          return { name: session.authenticated ? "dashboard" : "login", replace: true };
        }
        return true;
      }
      if (to.name === "login") {
        if (session.needsSetup) return { name: "setup", replace: true };
        if (session.authenticated) {
          const redirect = normalizeInternalPath(to.query.redirect);
          return redirect ?? { name: "dashboard", replace: true };
        }
      }
      if (to.name === "setup" && !session.needsSetup) {
        return { name: session.authenticated ? "dashboard" : "login", replace: true };
      }
      return true;
    }

    if (session.needsSetup) {
      return { name: "setup", replace: true };
    }
    if (!session.authenticated) {
      return {
        name: "login",
        query: { redirect: normalizeInternalPath(to.fullPath) ?? undefined },
        replace: true,
      };
    }
    if (to.meta.superadminOnly && !session.isSuperadmin) {
      return { name: "dashboard", replace: true };
    }
    return true;
  });

  router.afterEach((to) => {
    document.title = to.meta.title ? `${to.meta.title} · OpenCodex` : "OpenCodex Admin";
  });
}

import { createApp } from "vue";
import { createPinia } from "pinia";
import { VueQueryPlugin } from "@tanstack/vue-query";
import App from "./App.vue";
import { createAppRouter } from "./router";
import { installElementPlus } from "./plugins/element-plus";
import { attachSessionQueryCacheReset, createQueryClient } from "./query-client";
import { useThemeStore } from "./stores/theme";
import { normalizeInternalPath } from "./router/url";
import { setUnauthorizedHandler } from "@/shared/http/client";
import { useSessionStore } from "@/modules/auth/stores/session";
import "@/styles/index.css";

/**
 * 应用启动：安装插件 -> 初始化主题 -> 挂载 -> 注册会话过期处理。
 *
 * 首屏数据由路由守卫触发，挂载后立即显示加载态，不阻塞白屏。
 */
export function bootstrap(): void {
  const app = createApp(App);
  const pinia = createPinia();
  app.use(pinia);

  const router = createAppRouter();
  app.use(router);
  const queryClient = createQueryClient();
  app.use(VueQueryPlugin, { queryClient });
  // 账号切换/退出/401 时取消在途查询并清空缓存；queryKey 另带账号作用域双保险。
  attachSessionQueryCacheReset(useSessionStore(pinia), queryClient);
  installElementPlus(app);
  useThemeStore(pinia).init();

  app.mount("#app");

  // 会话过期统一收敛：清空 store 并带 redirect 跳转登录，避免局部 401 处理不一致。
  void router
    .isReady()
    .then(() => {
      setUnauthorizedHandler(() => {
        const session = useSessionStore(pinia);
        session.expire();
        const current = router.currentRoute.value;
        if (current.meta.public) return;
        void router.replace({
          name: "login",
          query: { redirect: normalizeInternalPath(current.fullPath) ?? undefined },
        });
      });
    })
    .catch(() => {
      // 首次导航失败会由 /init-error 路由承担展示；这里不重复处理。
    });
}

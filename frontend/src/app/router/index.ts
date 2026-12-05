import { createRouter, createWebHistory } from "vue-router";
import { installRouterGuards } from "./guards";
import { routes } from "./routes";
import "./types";

export function createAppRouter() {
  const router = createRouter({
    history: createWebHistory(import.meta.env.BASE_URL),
    routes,
    scrollBehavior() {
      return { top: 0 };
    },
  });
  installRouterGuards(router);
  return router;
}

export type AppRouter = ReturnType<typeof createAppRouter>;

import type { RouteRecordRaw } from "vue-router";
import {
  Connection,
  DataLine,
  Key,
  Money,
  Search,
  Setting,
  Tickets,
  User,
} from "@element-plus/icons-vue";

/**
 * 业务路由表。菜单项由 `meta.menu` 自动派生，权限由 `meta.superadminOnly` 声明，
 * 避免菜单可见性与路由权限出现两套事实。
 *
 * 页面组件自行通过领域 API / session store 获取数据与权限，路由不再注入 `api` 等 props。
 */
export const businessRoutes: RouteRecordRaw[] = [
  {
    path: "dashboard",
    name: "dashboard",
    component: () => import("@/modules/dashboard/views/DashboardView.vue"),
    meta: {
      title: "仪表盘",
      scroll: true,
      menu: { label: "仪表盘", icon: DataLine, order: 10 },
    },
  },
  {
    path: "channels",
    name: "channels",
    component: () => import("@/modules/channels/views/ChannelsView.vue"),
    meta: {
      title: "渠道配置",
      menu: { label: "渠道配置", icon: Connection, order: 20 },
    },
  },
  {
    path: "api-keys",
    name: "api-keys",
    component: () => import("@/modules/access-keys/views/AccessKeysView.vue"),
    meta: {
      title: "API Key 管理",
      menu: { label: "API Key 管理", icon: Key, order: 30 },
    },
  },
  {
    path: "users",
    name: "users",
    component: () => import("@/modules/users/views/UsersView.vue"),
    meta: {
      title: "用户管理",
      superadminOnly: true,
      menu: { label: "用户管理", icon: User, order: 40 },
    },
  },
  {
    path: "web-search",
    name: "web-search",
    component: () => import("@/modules/web-search/views/WebSearchView.vue"),
    meta: {
      title: "Web Search",
      superadminOnly: true,
      menu: { label: "Web Search", icon: Search, order: 50 },
    },
  },
  {
    path: "model-catalog",
    name: "model-catalog",
    component: () => import("@/modules/model-catalog/views/ModelCatalogView.vue"),
    meta: {
      title: "模型信息",
      superadminOnly: true,
      menu: { label: "模型信息", icon: Money, order: 60 },
    },
  },
  {
    path: "system-settings",
    name: "system-settings",
    component: () => import("@/modules/system-settings/views/SystemSettingsView.vue"),
    meta: {
      title: "系统设置",
      menu: { label: "系统设置", icon: Setting, order: 70 },
    },
  },
  {
    path: "logs",
    name: "logs",
    component: () => import("@/modules/logs/views/LogsView.vue"),
    meta: {
      title: "请求日志",
      menu: { label: "请求日志", icon: Tickets, order: 80 },
    },
  },
];

export const routes: RouteRecordRaw[] = [
  {
    path: "/",
    component: () => import("@/app/layouts/AdminLayout.vue"),
    children: [
      { path: "", redirect: { name: "dashboard" } },
      ...businessRoutes,
    ],
  },
  {
    path: "/login",
    name: "login",
    component: () => import("@/modules/auth/views/LoginView.vue"),
    meta: { title: "登录", public: true },
  },
  {
    path: "/setup",
    name: "setup",
    component: () => import("@/modules/auth/views/SetupView.vue"),
    meta: { title: "初始化", public: true },
  },
  {
    path: "/init-error",
    name: "init-error",
    component: () => import("@/app/views/InitErrorView.vue"),
    meta: { title: "初始化失败", public: true },
  },
  {
    path: "/:pathMatch(.*)*",
    name: "not-found",
    component: () => import("@/app/views/NotFoundView.vue"),
    meta: { title: "页面不存在", public: true },
  },
];

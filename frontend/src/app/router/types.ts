import type { Component } from "vue";

export interface MenuMeta {
  label: string;
  icon: Component;
  order: number;
}

declare module "vue-router" {
  interface RouteMeta {
    /** 浏览器标题。 */
    title?: string;
    /** 是否无需登录即可访问。 */
    public?: boolean;
    /** 仅超级管理员可访问。 */
    superadminOnly?: boolean;
    /** 页面根节点是否需要 `.section-scroll` 滚动容器。 */
    scroll?: boolean;
    /** 左侧菜单配置；没有该字段的路由不出现在菜单中。 */
    menu?: MenuMeta;
  }
}

export {};

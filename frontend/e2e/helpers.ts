import { expect, type Page } from "@playwright/test";

/**
 * E2E 共享工具：登录、路径断言、控制台错误采集、菜单页面清单。
 *
 * 断言以可访问文案（role/heading/button name）为主，页面重构后只要中文文案和
 * 语义结构保持不变即可继续通过。
 */

/**
 * E2E 应用地址，与 playwright.config.ts 的 baseURL 保持一致；
 * 端口可通过 E2E_APP_PORT 覆盖（用于本地 5174 被占用时换端口）。
 */
export const APP_ORIGIN = `http://127.0.0.1:${process.env.E2E_APP_PORT ?? "5174"}`;

export interface MenuPageDefinition {
  /** 应用内路由 path（不含 /admin base）。 */
  path: string;
  /** meta.title / 左侧菜单文案 / 页面 h2 文案（三者按架构约定一致）。 */
  title: string;
}

/** 当前管理台的 8 个菜单页面（顺序与菜单 order 一致）。 */
export const MENU_PAGES: MenuPageDefinition[] = [
  { path: "dashboard", title: "仪表盘" },
  { path: "channels", title: "渠道配置" },
  { path: "api-keys", title: "API Key 管理" },
  { path: "users", title: "用户管理" },
  { path: "web-search", title: "Web Search" },
  { path: "model-catalog", title: "模型信息" },
  { path: "system-settings", title: "系统设置" },
  { path: "logs", title: "请求日志" },
];

export function findMenuPage(path: string): MenuPageDefinition {
  const target = MENU_PAGES.find((item) => item.path === path);
  if (!target) throw new Error(`未登记的路由页面: ${path}`);
  return target;
}

export interface PageIssues {
  consoleErrors: string[];
  pageErrors: string[];
}

/** 采集控制台 error 与未捕获异常，供用例结束时统一断言。 */
export function trackPageIssues(page: Page): PageIssues {
  const issues: PageIssues = { consoleErrors: [], pageErrors: [] };
  page.on("console", (message) => {
    if (message.type() === "error") issues.consoleErrors.push(message.text());
  });
  page.on("pageerror", (error) => issues.pageErrors.push(error.message));
  return issues;
}

export function expectNoPageIssues(issues: PageIssues): void {
  expect(issues.pageErrors, "页面不应出现未捕获异常").toEqual([]);
  expect(issues.consoleErrors, "控制台不应出现 error 输出").toEqual([]);
}

/**
 * 读取真实地址。
 *
 * vue-router 通过 history.replaceState 改地址，Playwright 的 page.url() 在部分
 * 场景下会滞后一帧，因此路由跳转断言统一读 window.location。
 */
export async function currentPath(page: Page): Promise<string> {
  return page.evaluate(
    () => `${window.location.pathname}${window.location.search}${window.location.hash}`,
  );
}

export async function waitForPath(page: Page, pattern: RegExp, timeout = 20_000): Promise<void> {
  await expect
    .poll(() => currentPath(page), { timeout, message: `等待地址匹配 ${pattern}` })
    .toMatch(pattern);
}

export interface LoginOptions {
  username?: string;
  password?: string;
  /** 登录成功后应到达的地址；默认仪表盘。 */
  expectPath?: RegExp;
}

/** 通过登录页表单登录。mock API 支持 admin/change-me 与 viewer/change-me。 */
export async function login(page: Page, options: LoginOptions = {}): Promise<void> {
  const {
    username = "admin",
    password = "change-me",
    expectPath = /\/admin\/dashboard$/,
  } = options;

  const path = await currentPath(page);
  if (!path.startsWith("/admin/login")) {
    await page.goto("/admin/login", { waitUntil: "domcontentloaded" });
  }
  await page.locator("input[autocomplete='username']").fill(username);
  await page.locator("input[autocomplete='current-password']").fill(password);
  await page.getByRole("button", { name: "登录", exact: true }).click();
  await waitForPath(page, expectPath);
}

/** 断言页面 h2 与浏览器标题都符合路由 meta。 */
export async function expectPageRendered(page: Page, target: MenuPageDefinition): Promise<void> {
  await expect(
    page.getByRole("heading", { level: 2, name: target.title, exact: true }),
  ).toBeVisible();
  await expect(page).toHaveTitle(`${target.title} · OpenCodex`);
}

export async function expectPathIs(page: Page, target: MenuPageDefinition): Promise<void> {
  await waitForPath(page, new RegExp(`/admin/${target.path}$`));
}

/** 点击左侧菜单进入页面，并断言 h2/标题/地址。 */
export async function openMenuPage(page: Page, target: MenuPageDefinition): Promise<void> {
  // Element Plus 的 el-menu 渲染 role=menubar / menuitem，用角色断言可避免绑定内部类名。
  await page.getByRole("menuitem", { name: target.title, exact: true }).click();
  await expectPathIs(page, target);
  await expectPageRendered(page, target);
}

/** 直接输入地址打开页面（用于深链接场景）。 */
export async function gotoPage(page: Page, target: MenuPageDefinition): Promise<void> {
  await page.goto(`/admin/${target.path}`, { waitUntil: "domcontentloaded" });
  await expectPageRendered(page, target);
}

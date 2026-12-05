import { expect, test } from "@playwright/test";
import {
  currentPath,
  expectNoPageIssues,
  expectPageRendered,
  findMenuPage,
  login,
  trackPageIssues,
  waitForPath,
} from "./helpers";

/**
 * 登录 / 初始化 / 会话相关冒烟。
 *
 * mock API 的会话由 cookie 表达（见 e2e/mock-api-server.mjs），每个 test 的
 * browser context 天然隔离，不需要额外的状态重置。
 */
test.describe("认证与初始化", () => {
  test("未登录访问受保护路由会跳转登录页并保留 redirect", async ({ page }) => {
    const issues = trackPageIssues(page);

    await page.goto("/admin/logs", { waitUntil: "domcontentloaded" });
    await waitForPath(page, /\/admin\/login\?redirect=/);

    const path = await currentPath(page);
    expect(path).toContain("redirect=");
    // redirect 指回原始受保护路由，登录后可以直接回跳。
    expect(decodeURIComponent(path)).toContain("/logs");

    await expect(page.getByText("OpenCodex 管理台")).toBeVisible();
    await expect(page).toHaveTitle("登录 · OpenCodex");

    expectNoPageIssues(issues);
  });

  test("admin/change-me 登录后进入仪表盘", async ({ page }) => {
    const issues = trackPageIssues(page);
    const dashboard = findMenuPage("dashboard");

    await page.goto("/admin/login", { waitUntil: "domcontentloaded" });
    await expect(page.getByText("请输入用户名和密码")).toBeVisible();

    await login(page, { username: "admin", password: "change-me" });

    await expectPageRendered(page, dashboard);
    expect(await currentPath(page)).toBe("/admin/dashboard");
    // 头部展示当前登录用户与权限标签。
    await expect(page.locator(".current-user").first()).toContainText("admin");
    await expect(page.locator(".current-user").first()).toContainText("超级管理员");

    expectNoPageIssues(issues);
  });

  test("从登录页带 redirect 回跳到原始受保护路由", async ({ page }) => {
    const issues = trackPageIssues(page);
    const logs = findMenuPage("logs");

    await page.goto("/admin/logs", { waitUntil: "domcontentloaded" });
    await waitForPath(page, /\/admin\/login\?redirect=/);
    await login(page, { expectPath: /\/admin\/logs$/ });

    await expectPageRendered(page, logs);
    expect(await currentPath(page)).toBe("/admin/logs");

    expectNoPageIssues(issues);
  });

  test("退出登录后回到登录页，再访问受保护路由仍被拦截", async ({ page }) => {
    const issues = trackPageIssues(page);

    await page.goto("/admin/dashboard", { waitUntil: "domcontentloaded" });
    await waitForPath(page, /\/admin\/login/);
    await login(page);

    await page.getByRole("button", { name: "退出", exact: true }).click();
    await expect(page.getByRole("button", { name: "退出登录", exact: true })).toBeVisible();
    await page.getByRole("button", { name: "退出登录", exact: true }).click();
    await waitForPath(page, /\/admin\/login$/);
    await expect(page.getByText("请输入用户名和密码")).toBeVisible();

    await page.goto("/admin/users", { waitUntil: "domcontentloaded" });
    await waitForPath(page, /\/admin\/login\?redirect=/);

    expectNoPageIssues(issues);
  });

  test("初始化流程：setup_required=true 时进入初始化页并在提交后进入仪表盘", async ({
    page,
    context,
  }) => {
    const issues = trackPageIssues(page);
    const dashboard = findMenuPage("dashboard");

    // mock 用 cookie 表达「尚未初始化」，因此在首个请求前写入。
    await context.addCookies([
      {
        name: "mock_setup",
        value: "required",
        domain: "127.0.0.1",
        path: "/",
        httpOnly: true,
        sameSite: "Lax",
      },
    ]);

    await page.goto("/admin/dashboard", { waitUntil: "domcontentloaded" });
    await waitForPath(page, /\/admin\/setup$/);
    await expect(page.getByText("OpenCodex 初始化")).toBeVisible();

    await page.locator("input[autocomplete='username']").fill("admin");
    await page.locator("input[autocomplete='new-password']").fill("change-me");
    await page.getByRole("button", { name: "完成初始化", exact: true }).click();

    await waitForPath(page, /\/admin\/dashboard$/);
    await expectPageRendered(page, dashboard);

    expectNoPageIssues(issues);
  });
});

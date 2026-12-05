import { expect, test } from "@playwright/test";
import {
  currentPath,
  expectNoPageIssues,
  findMenuPage,
  gotoPage,
  login,
  trackPageIssues,
  waitForPath,
} from "./helpers";

/** 在弹窗/抽屉遮罩挡住侧栏时，用 DOM click 触发菜单（等价用户点击，仍走 vue-router 守卫）。 */
async function clickMenuByText(page: Parameters<typeof currentPath>[0], label: string): Promise<void> {
  await page.evaluate((text) => {
    const items = Array.from(document.querySelectorAll(".side-menu .el-menu-item"));
    const target = items.find((item) => (item.textContent ?? "").includes(text));
    (target as HTMLElement | undefined)?.click();
  }, label);
}

/**
 * 未保存变更保护回归：编辑弹窗脏状态下，路由离开与关闭弹窗都必须确认；
 * 取消后停留在原页面/保留弹窗。使用 mock API，不写任何真实数据。
 */
test.describe("未保存变更保护", () => {
  test("用户弹窗脏状态下路由离开与关闭均需确认", async ({ page }) => {
    const issues = trackPageIssues(page);
    await login(page);
    await gotoPage(page, findMenuPage("users"));

    await page.getByRole("button", { name: "新增用户", exact: true }).click();
    const dialog = page.locator(".el-dialog").first();
    await expect(dialog).toBeVisible();
    await dialog.locator("input").first().fill("dirty-user");

    // 点击菜单触发 SPA 路由离开（遮罩挡住真实鼠标，用 DOM click）
    await clickMenuByText(page, "请求日志");
    const routeBox = page.locator(".el-message-box");
    await expect(routeBox).toBeVisible();
    await expect(routeBox).toContainText("当前页面有未保存的修改");
    await routeBox.getByRole("button", { name: "继续编辑", exact: true }).click();
    await expect(routeBox).toBeHidden();
    await expect(dialog).toBeVisible();
    expect(await currentPath(page)).toContain("/admin/users");

    // 关闭弹窗（X）需要确认；取消后弹窗保留
    await page.locator(".el-dialog__headerbtn").first().click();
    const closeBox = page.locator(".el-message-box");
    await expect(closeBox).toBeVisible();
    await expect(closeBox).toContainText("放弃未保存的修改？");
    await closeBox.getByRole("button", { name: "继续编辑", exact: true }).click();
    await expect(closeBox).toBeHidden();
    await expect(dialog).toBeVisible();

    // 再次关闭并确认放弃：弹窗关闭，页面仍在用户管理
    await page.locator(".el-dialog__headerbtn").first().click();
    await expect(page.locator(".el-message-box")).toBeVisible();
    await page.locator(".el-message-box").getByRole("button", { name: "放弃", exact: true }).click();
    await expect(page.locator(".el-dialog").first()).toBeHidden();
    await waitForPath(page, /\/admin\/users$/);

    // 干净状态下导航不再拦截
    await clickMenuByText(page, "请求日志");
    await waitForPath(page, /\/admin\/logs$/);
    await expect(page.locator(".el-message-box")).toBeHidden();

    expectNoPageIssues(issues);
  });

  test("注销前先确认未保存草稿，取消则保持登录", async ({ page }) => {
    const issues = trackPageIssues(page);
    await login(page);
    await gotoPage(page, findMenuPage("users"));

    await page.getByRole("button", { name: "新增用户", exact: true }).click();
    const dialog = page.locator(".el-dialog").first();
    await dialog.locator("input").first().fill("dirty-logout");

    // 遮罩会挡住头部按钮，用 DOM click 触发注销入口。
    await page.locator(".logout-btn").dispatchEvent("click");
    await page.getByRole("button", { name: "退出登录", exact: true }).click();
    const discardBox = page.locator(".el-message-box");
    await expect(discardBox).toBeVisible();
    await expect(discardBox).toContainText("放弃未保存的修改？");
    await discardBox.getByRole("button", { name: "继续编辑", exact: true }).click();
    await expect(discardBox).toBeHidden();
    // 取消放弃 = 取消注销：仍在用户管理且弹窗保留
    expect(await currentPath(page)).toContain("/admin/users");
    await expect(dialog).toBeVisible();

    // 再次注销并确认放弃：正常进入登录页，不被草稿守卫拦住
    await page.locator(".logout-btn").dispatchEvent("click");
    await page.getByRole("button", { name: "退出登录", exact: true }).click();
    await expect(page.locator(".el-message-box")).toBeVisible();
    await page.locator(".el-message-box").getByRole("button", { name: "放弃", exact: true }).click();
    await waitForPath(page, /\/admin\/login/);

    expectNoPageIssues(issues);
  });

  test("401 会话失效跳登录不被草稿保护拦截", async ({ page }) => {
    const issues = trackPageIssues(page);
    await login(page);
    await gotoPage(page, findMenuPage("users"));

    await page.getByRole("button", { name: "新增用户", exact: true }).click();
    const dialog = page.locator(".el-dialog").first();
    await dialog.locator("input").first().fill("dirty-401");

    // 让用户列表请求返回 401，触发全局会话失效跳登录。
    await page.route("**/admin/users**", (route) =>
      route.fulfill({
        status: 401,
        contentType: "application/json",
        body: JSON.stringify({ succeeded: false, ErrorCode: 401, ErrorMsg: "未登录" }),
      }),
    );
    await page.getByRole("button", { name: "刷新", exact: true }).dispatchEvent("click");

    await waitForPath(page, /\/admin\/login/);
    await expect(page.locator(".el-message-box")).toBeHidden();
    await page.unroute("**/admin/users**");

    // 测试刻意触发的 401 会在控制台产生一条网络资源错误；除此之外不应有 error。
    expect(issues.pageErrors).toEqual([]);
    expect(issues.consoleErrors.every((message) => message.includes("401"))).toBe(true);
  });
});

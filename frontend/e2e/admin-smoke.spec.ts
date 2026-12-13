import { expect, test } from "@playwright/test";
import {
  MENU_PAGES,
  expectNoPageIssues,
  expectPageRendered,
  findMenuPage,
  gotoPage,
  login,
  openMenuPage,
  trackPageIssues,
} from "./helpers";

/**
 * 管理台页面冒烟：菜单遍历、深链接、关键交互、控制台零错误。
 *
 * 断言只用可访问文案/角色（h2、button name、dialog name），不依赖页面内部类名，
 * 页面按模块迁移后只要业务文案与语义结构不变即可继续通过。
 */
test.describe("管理台冒烟", () => {
  test("登录后左侧菜单展示 8 个入口且顺序稳定", async ({ page }) => {
    const issues = trackPageIssues(page);

    await login(page);
    await expectPageRendered(page, findMenuPage("dashboard"));

    const menuItems = page.getByRole("menuitem");
    await expect(menuItems).toHaveCount(MENU_PAGES.length);
    for (const [index, target] of MENU_PAGES.entries()) {
      await expect(menuItems.nth(index)).toHaveAccessibleName(target.title);
    }

    expectNoPageIssues(issues);
  });

  test("逐个菜单页面渲染正确的 h2 与浏览器标题且无控制台错误", async ({ page }) => {
    test.slow();
    const issues = trackPageIssues(page);

    await login(page);
    for (const target of MENU_PAGES) {
      await openMenuPage(page, target);
    }

    expectNoPageIssues(issues);
  });

  test("深链接直接打开并刷新后仍渲染页面", async ({ page }) => {
    const issues = trackPageIssues(page);
    const channels = findMenuPage("channels");
    const logs = findMenuPage("logs");

    await login(page);

    await gotoPage(page, channels);
    await page.reload({ waitUntil: "domcontentloaded" });
    await expectPageRendered(page, channels);

    // 带实时流的页面刷新后也要能重新挂载。
    await gotoPage(page, logs);
    await page.reload({ waitUntil: "domcontentloaded" });
    await expectPageRendered(page, logs);

    expectNoPageIssues(issues);
  });

  test("仪表盘刷新按钮可用且实时流通过 vite 代理连上 mock", async ({ page }) => {
    const issues = trackPageIssues(page);

    await login(page);
    await expect(page.getByRole("button", { name: "刷新", exact: true })).toBeVisible();
    await page.getByRole("button", { name: "刷新", exact: true }).click();
    await expect(page.getByRole("heading", { level: 2, name: "仪表盘" })).toBeVisible();

    // mock 的 /monitor/*/stream 会先发一帧业务事件再定期心跳，页面收到后状态应为「实时更新中」。
    // 这条断言同时验证了 SSE 经过 vite proxy 转发仍然可用（队列/错误两张卡片各有一个状态）。
    await expect(page.getByText("实时更新中", { exact: true }).first()).toBeVisible();

    expectNoPageIssues(issues);
  });

  test("渠道页可以打开并关闭新增渠道抽屉", async ({ page }) => {
    const issues = trackPageIssues(page);

    await login(page);
    await gotoPage(page, findMenuPage("channels"));

    await page.getByRole("button", { name: "新增渠道", exact: true }).click();
    const drawer = page.getByRole("dialog", { name: "新增渠道" });
    await expect(drawer).toBeVisible();
    await expect(drawer.getByRole("button", { name: "保存渠道", exact: true })).toBeVisible();
    await drawer.getByRole("button", { name: "取消", exact: true }).click();
    await expect(drawer).toBeHidden();

    expectNoPageIssues(issues);
  });

  test("渠道列表跨布局恢复选择，切换视图与刷新清空选择", async ({ page }) => {
    const issues = trackPageIssues(page);
    const channels = [
      {
        id: "primary", name: "主渠道", owner_username: "admin", group_name: "生产",
        type: "chat", baseurl: "https://api.example.com/v1", priority: 10,
        capacity: 8, active_requests: 2, enabled: true, health_status: "closed",
        headers: {}, compat: {}, models: [{ model: "gpt-4o", upstream_model: "gpt-4o" }],
      },
      {
        id: "image", name: "图片备用", owner_username: "viewer", group_name: "",
        type: "images", baseurl: "https://images.example.com/v1", priority: 5,
        capacity: null, active_requests: 0, enabled: false, health_status: "open",
        headers: {}, compat: {}, models: [],
      },
    ];
    await page.route("**/admin/channels", async route => {
      if (route.request().resourceType() === "document") {
        await route.continue();
      } else {
        await route.fulfill({ json: { channels } });
      }
    });
    await login(page);
    await gotoPage(page, findMenuPage("channels"));
    await page.setViewportSize({ width: 390, height: 844 });
    const raw = page.getByRole("tabpanel", { name: "原始列表" });
    const mobileSelection = raw.getByRole("checkbox", { name: "选择渠道 主渠道" });
    // Element Plus 隐藏原生 input，由可见 label 提供点击区域。
    await mobileSelection.locator("xpath=ancestor::label").click();
    await expect(mobileSelection).toBeChecked();
    await expect(raw.getByText("已选 1 个", { exact: true })).toBeVisible();
    await expect(page.getByRole("button", { name: "批量测试", exact: true })).toBeEnabled();

    await page.setViewportSize({ width: 1440, height: 1000 });
    const primaryRow = raw.getByRole("row").filter({ hasText: "主渠道" });
    await expect(primaryRow.getByRole("checkbox")).toBeChecked();
    await expect(raw.getByRole("columnheader", { name: "所属用户" })).toBeVisible();
    await page.setViewportSize({ width: 1100, height: 1000 });
    await expect(raw.getByRole("columnheader", { name: "所属用户" })).toHaveCount(0);
    await expect(primaryRow.getByRole("checkbox")).toBeChecked();

    await page.getByRole("tab", { name: "归并视图", exact: true }).click();
    await expect(page.getByRole("button", { name: "批量编辑", exact: true })).toBeDisabled();
    await page.getByRole("tab", { name: "原始列表", exact: true }).click();
    await expect(primaryRow.getByRole("checkbox")).not.toBeChecked();
    await primaryRow.locator("label").click();
    await expect(page.getByRole("button", { name: "批量编辑", exact: true })).toBeEnabled();
    await page.getByRole("button", { name: "刷新", exact: true }).click();
    await expect(primaryRow.getByRole("checkbox")).not.toBeChecked();
    await expect(page.getByRole("button", { name: "批量编辑", exact: true })).toBeDisabled();

    await page.setViewportSize({ width: 390, height: 844 });
    const imageSelection = raw.getByRole("checkbox", { name: "选择渠道 图片备用" });
    await imageSelection.locator("xpath=ancestor::label").click();
    await expect(page.getByRole("button", { name: "批量编辑", exact: true })).toBeEnabled();
    await expect(page.getByRole("button", { name: "批量测试", exact: true })).toBeDisabled();
    expectNoPageIssues(issues);
  });

  test("用户管理可以打开并关闭新增用户弹窗", async ({ page }) => {
    const issues = trackPageIssues(page);

    await login(page);
    await gotoPage(page, findMenuPage("users"));

    await page.getByRole("button", { name: "新增用户", exact: true }).click();
    const dialog = page.getByRole("dialog", { name: "新增用户" });
    await expect(dialog).toBeVisible();
    await expect(dialog.getByRole("button", { name: "创建用户", exact: true })).toBeVisible();
    await dialog.getByRole("button", { name: "取消", exact: true }).click();
    await expect(dialog).toBeHidden();

    expectNoPageIssues(issues);
  });

  test("普通用户看不到超级管理员菜单，直接访问超管路由会回到仪表盘", async ({ page }) => {
    const issues = trackPageIssues(page);
    const dashboard = findMenuPage("dashboard");

    await login(page, { username: "viewer", password: "change-me" });
    await expectPageRendered(page, dashboard);
    await expect(page.locator(".current-user").first()).toContainText("普通用户");

    await expect(page.getByRole("menuitem", { name: "用户管理", exact: true })).toHaveCount(0);
    await expect(page.getByRole("menuitem", { name: "Web Search", exact: true })).toHaveCount(0);
    await expect(page.getByRole("menuitem", { name: "模型信息", exact: true })).toHaveCount(0);

    await page.goto("/admin/users", { waitUntil: "domcontentloaded" });
    await expectPageRendered(page, dashboard);
    expect(await page.evaluate(() => window.location.pathname)).toBe("/admin/dashboard");

    expectNoPageIssues(issues);
  });
});

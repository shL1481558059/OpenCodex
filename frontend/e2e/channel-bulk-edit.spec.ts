import { expect, test, type Page } from "@playwright/test";
import { expectNoPageIssues, findMenuPage, gotoPage, login, trackPageIssues } from "./helpers";

const base = {
  owner_username: "admin", baseurl: "https://example.com/v1", apikey: "mock-key", auth_mode: "config",
  headers: {}, compat: {}, timeout_seconds: 120, circuit_break_duration_seconds: 0, retry_count: 3,
  capacity: 8, active_requests: 0, health_status: "closed", models: [],
};

async function setup(page: Page) {
  let channels = [
    { ...base, id: "primary", name: "主渠道", type: "chat", group_name: "生产", enabled: true, priority: 10 },
    { ...base, id: "images", name: "图片渠道", type: "images", group_name: "图像", enabled: false, priority: 5, retry_count: 0 },
  ];
  const writes: Array<{ channel_ids: string[]; patch: Record<string, unknown> }> = [];
  await page.route(/\/admin\/channels(?:\/batch)?$/, async route => {
    const request = route.request();
    if (request.resourceType() === "document") {
      await route.continue();
    } else if (request.method() === "GET") {
      await route.fulfill({ json: { channels } });
    } else {
      expect(request.method()).toBe("PATCH");
      const payload = request.postDataJSON() as { channel_ids: string[]; patch: Record<string, unknown> };
      writes.push(payload);
      channels = channels.map(row => payload.channel_ids.includes(row.id) ? { ...row, ...payload.patch } : row);
      await route.fulfill({ json: { count: payload.channel_ids.length } });
    }
  });
  await login(page);
  await gotoPage(page, findMenuPage("channels"));
  return { writes };
}

async function select(page: Page, name: string) {
  const row = page.getByRole("tabpanel", { name: "原始列表" }).getByRole("row").filter({ hasText: name });
  await row.locator("label").click();
  await expect(row.getByRole("checkbox")).toBeChecked();
}

test.describe("批量渠道编辑", () => {
  test("只提交勾选字段，包含图片时禁用重试，成功后刷新并清空选择", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page);
    await select(page, "主渠道");
    await select(page, "图片渠道");
    await page.getByRole("button", { name: "批量编辑", exact: true }).click();
    const dialog = page.getByRole("dialog", { name: "批量编辑渠道" });
    await expect(dialog.getByText("将修改 2 个渠道", { exact: true })).toBeVisible();
    await page.screenshot({ path: "../output/playwright/channel-bulk-edit-desktop-verified.png", animations: "disabled" });
    await page.setViewportSize({ width: 390, height: 844 });
    await expect(dialog.locator(".el-dialog")).toHaveClass(/is-fullscreen/);
    await expect(dialog.getByText("将修改 2 个渠道", { exact: true })).toBeVisible();
    await page.screenshot({ path: "../output/playwright/channel-bulk-edit-mobile-verified.png", animations: "disabled" });
    await page.setViewportSize({ width: 1440, height: 1000 });
    await expect(dialog.getByRole("checkbox", { name: "重试次数", exact: true })).toBeDisabled();
    await expect(dialog.locator(".bulk-edit-row").filter({ hasText: "重试次数" }).getByRole("spinbutton")).toBeDisabled();
    await dialog.getByRole("checkbox", { name: "分组", exact: true }).locator("xpath=ancestor::label").click();
    await dialog.locator(".bulk-edit-row").filter({ hasText: "分组" }).getByRole("textbox").fill(" 共同分组 ");
    await dialog.getByRole("checkbox", { name: "优先级", exact: true }).locator("xpath=ancestor::label").click();
    const priorityRow = dialog.locator(".bulk-edit-row").filter({ hasText: "优先级" });
    const priority = priorityRow.getByRole("spinbutton");
    expect(await priority.evaluate(element => (element as HTMLInputElement).disabled)).toBe(false);
    // InputNumber 的 ARIA 是库既有挂载快照，沿可用步进按钮完成真实输入。
    for (let index = 0; index < 9; index += 1) {
      await priorityRow.getByRole("button", { name: "增加数值", exact: true }).click();
    }
    await expect(priority).toHaveValue("9");
    await dialog.getByRole("button", { name: "应用修改", exact: true }).click();
    await expect(dialog).toBeHidden();
    expect(writes).toEqual([{ channel_ids: ["primary", "images"], patch: { group_name: "共同分组", priority: 9 } }]);
    await expect(page.getByRole("row").filter({ hasText: "主渠道" })).toContainText("共同分组");
    await expect(page.getByRole("row").filter({ hasText: "图片渠道" })).toContainText("共同分组");
    await expect(page.getByRole("button", { name: "批量编辑", exact: true })).toBeDisabled();
    await expect(page.getByText("已更新 2 个渠道", { exact: true })).toBeVisible();
    expectNoPageIssues(issues);
  });

  test("未勾选不写入，勾选即脏，取消/X 确认后保留原选择", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page);
    await select(page, "主渠道");
    await page.getByRole("button", { name: "批量编辑", exact: true }).click();
    const dialog = page.getByRole("dialog", { name: "批量编辑渠道" });
    await dialog.getByRole("button", { name: "应用修改", exact: true }).click();
    await expect(page.getByText("请选择要修改的字段", { exact: true })).toBeVisible();
    expect(writes).toEqual([]);
    await dialog.getByRole("checkbox", { name: "分组", exact: true }).locator("xpath=ancestor::label").click();
    await dialog.getByRole("button", { name: "取消", exact: true }).click();
    const box = page.locator(".el-message-box:visible");
    await expect(box).toContainText("放弃未保存的修改？");
    await box.getByRole("button", { name: "继续编辑", exact: true }).click();
    await expect(box).toBeHidden();
    await expect(dialog).toBeVisible();
    await dialog.getByRole("button", { name: "关闭此对话框", exact: true }).click();
    await expect(box).toContainText("放弃未保存的修改？");
    await box.getByRole("button", { name: "放弃", exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByRole("row").filter({ hasText: "主渠道" }).getByRole("checkbox")).toBeChecked();
    await expect(page.getByRole("button", { name: "批量编辑", exact: true })).toBeEnabled();
    await page.getByRole("menuitem", { name: "请求日志", exact: true }).click();
    await expect(page.getByRole("heading", { level: 2, name: "请求日志" })).toBeVisible();
    await expect(box).toHaveCount(0);
    expectNoPageIssues(issues);
  });
});

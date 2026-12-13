import { expect, test, type Locator, type Page } from "@playwright/test";
import { expectNoPageIssues, findMenuPage, gotoPage, login, trackPageIssues } from "./helpers";

const channel = {
  id: "primary", name: "主渠道", owner_username: "admin", group_name: "生产",
  type: "chat", baseurl: "https://api.example.com/v1", apikey: "mock-key", auth_mode: "config",
  timeout_seconds: 120, circuit_break_duration_seconds: 0, retry_count: 3,
  priority: 10, capacity: 8, active_requests: 2, enabled: true, health_status: "closed",
  headers: { "X-Base": "value" }, compat: {},
  models: [{ model: "gpt-4o", upstream_model: "gpt-4o" }],
};

async function setup(page: Page) {
  let channels: Array<Record<string, unknown>> = [{ ...channel }];
  const writes: Array<{ method: string; payload: Record<string, unknown> }> = [];
  await page.route(/\/admin\/channels(?:\/primary)?$/, async route => {
    const request = route.request();
    if (request.resourceType() === "document") {
      await route.continue();
      return;
    }
    const method = request.method();
    if (method === "GET") {
      await route.fulfill({ json: { channels } });
      return;
    }
    expect(["POST", "PUT"]).toContain(method);
    const payload = request.postDataJSON() as Record<string, unknown>;
    writes.push({ method, payload });
    const saved = { ...channel, ...payload };
    channels = method === "POST" ? [...channels, saved] : channels.map(item => item.id === payload.id ? saved : item);
    await route.fulfill({ json: { channels } });
  });
  await login(page);
  await gotoPage(page, findMenuPage("channels"));
  return { writes };
}

async function fillRequired(drawer: Locator, name: string) {
  await drawer.getByLabel("名称", { exact: true }).fill(name);
  await drawer.getByLabel("Base URL", { exact: true }).fill("https://new.example.com/v1");
  await drawer.getByLabel("API Key", { exact: true }).fill("new-mock-key");
}

async function openEditor(page: Page) {
  const row = page.getByRole("tabpanel", { name: "原始列表" }).getByRole("row").filter({ hasText: "主渠道" });
  await row.getByRole("button", { name: "编辑", exact: true }).click();
  const drawer = page.getByRole("dialog", { name: "编辑渠道" });
  await expect(drawer).toBeVisible();
  return drawer;
}

test.describe("渠道编辑", () => {
  test("新建渠道保留模型映射、请求头与兼容规则的 POST 载荷", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page);
    await page.getByRole("button", { name: "新增渠道", exact: true }).click();
    const drawer = page.getByRole("dialog", { name: "新增渠道" });
    await fillRequired(drawer, " New Channel ");
    await drawer.getByLabel("分组", { exact: true }).fill(" Team A ");
    await drawer.getByPlaceholder('{"X-Test":"yes"}').fill('{"X-Test":"yes"}');
    await drawer.getByPlaceholder('name={"type":"text"}').fill("temperature=0.5");
    await drawer.getByRole("button", { name: "添加模型", exact: true }).click();
    const inputs = drawer.locator(".el-table").getByRole("textbox");
    await inputs.nth(0).fill("request-model");
    await inputs.nth(1).fill("upstream-model");
    await drawer.getByRole("button", { name: "保存渠道", exact: true }).click();
    await expect(drawer).toBeHidden();
    expect(writes).toHaveLength(1);
    expect(writes[0].method).toBe("POST");
    expect(writes[0].payload).toMatchObject({
      name: "New Channel", group_name: "Team A", type: "chat",
      baseurl: "https://new.example.com/v1", apikey: "new-mock-key", auth_mode: "config",
      timeout_seconds: 120, retry_count: 3, priority: 11, capacity: 3, enabled: true,
      headers: { "X-Test": "yes" },
      models: [{ model: "request-model", upstream_model: "upstream-model" }],
      compat: { force_params: { temperature: 0.5 } },
    });
    expect(writes[0].payload.id).toMatch(/^new-channel-/);
    await expect(page.getByRole("row").filter({ hasText: "New Channel" })).toBeVisible();
    expectNoPageIssues(issues);
  });

  test("编辑保留原 ID、PUT 与关闭后刷新", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page);
    const drawer = await openEditor(page);
    await drawer.getByLabel("名称", { exact: true }).fill("Edited Channel");
    await drawer.getByPlaceholder('{"X-Test":"yes"}').fill('{"X-Edited":"value"}');
    await drawer.getByRole("button", { name: "保存渠道", exact: true }).click();
    await expect(drawer).toBeHidden();
    expect(writes).toHaveLength(1);
    expect(writes[0]).toMatchObject({
      method: "PUT", payload: { id: "primary", name: "Edited Channel", priority: 10, headers: { "X-Edited": "value" } },
    });
    await expect(page.getByRole("row").filter({ hasText: "Edited Channel" })).toBeVisible();
    expectNoPageIssues(issues);
  });

  test("打开未改不脏，修改请求头后取消、路由和 X 均保持原确认", async ({ page }) => {
    const issues = trackPageIssues(page);
    await setup(page);
    const drawer = await openEditor(page);
    await drawer.getByRole("button", { name: "取消", exact: true }).click();
    await expect(drawer).toBeHidden();
    await expect(page.locator(".el-message-box")).toBeHidden();
    await openEditor(page);
    await drawer.getByPlaceholder('{"X-Test":"yes"}').fill('{"X-Dirty":"value"}');
    await drawer.getByRole("button", { name: "取消", exact: true }).click();
    const box = page.locator(".el-message-box:visible");
    await expect(box).toContainText("放弃未保存的修改？");
    await box.getByRole("button", { name: "继续编辑", exact: true }).click();
    await expect(box).toBeHidden();
    await expect(drawer).toBeVisible();
    await expect(drawer.getByPlaceholder('{"X-Test":"yes"}')).toHaveValue('{"X-Dirty":"value"}');
    // 遮罩挡住菜单，沿既有回归用 DOM 点击触发路由离开。
    await page.getByRole("menuitem", { name: "请求日志", exact: true }).evaluate((element: HTMLElement) => element.click());
    await expect(box).toContainText("当前页面有未保存的修改");
    await box.getByRole("button", { name: "继续编辑", exact: true }).click();
    await expect(box).toBeHidden();
    await drawer.getByRole("button", { name: "关闭此对话框", exact: true }).click();
    await expect(box).toContainText("放弃未保存的修改？");
    await box.getByRole("button", { name: "放弃", exact: true }).click();
    await expect(drawer).toBeHidden();
    await page.getByRole("menuitem", { name: "请求日志", exact: true }).click();
    await expect(page.getByRole("heading", { name: "请求日志", level: 2 })).toBeVisible();
    await expect(box).toBeHidden();
    expectNoPageIssues(issues);
  });

  test("移动图片渠道类型切换与方言保留原保存契约", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page);
    await page.setViewportSize({ width: 390, height: 844 });
    await page.getByRole("button", { name: "新增渠道", exact: true }).click();
    const drawer = page.getByRole("dialog", { name: "新增渠道" });
    await fillRequired(drawer, "Images Channel");
    await drawer.locator(".el-form-item").filter({ hasText: "服务类型" }).locator(".el-select").click();
    await page.getByRole("option", { name: "images", exact: true }).click();
    await expect(drawer.getByRole("spinbutton", { name: "重试次数", exact: true })).toBeDisabled();
    await expect(drawer.getByRole("spinbutton", { name: "重试次数", exact: true })).toHaveValue("0");
    await drawer.locator(".el-form-item").filter({ hasText: "图片 API 方言" }).locator(".el-select").click();
    await page.getByRole("option", { name: "xAI Images API", exact: true }).click();
    await drawer.getByRole("button", { name: "保存渠道", exact: true }).click();
    await expect(drawer).toBeHidden();
    expect(writes[0].payload).toMatchObject({ type: "images", retry_count: 0, compat: { images_api_dialect: "xai" } });
    expectNoPageIssues(issues);
  });

  test("非法请求头保持错误而非默认成功，修正后可保存", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page);
    await page.getByRole("button", { name: "新增渠道", exact: true }).click();
    const drawer = page.getByRole("dialog", { name: "新增渠道" });
    await fillRequired(drawer, "Headers Channel");
    await drawer.getByPlaceholder('{"X-Test":"yes"}').fill("[]");
    await drawer.getByRole("button", { name: "保存渠道", exact: true }).click();
    await expect(page.getByText("请求头必须是 JSON 对象", { exact: true })).toBeVisible();
    expect(writes).toEqual([]);
    await expect(drawer).toBeVisible();
    await drawer.getByPlaceholder('{"X-Test":"yes"}').fill("{}");
    await drawer.getByRole("button", { name: "保存渠道", exact: true }).click();
    await expect(drawer).toBeHidden();
    expect(writes).toHaveLength(1);
    expectNoPageIssues(issues);
  });

  test("模型发现读取未保存草稿，选取与批量编辑写回原映射", async ({ page }) => {
    const issues = trackPageIssues(page);
    await setup(page);
    const payloads: unknown[] = [];
    await page.route("**/admin/discover-models", async route => {
      payloads.push(route.request().postDataJSON());
      await route.fulfill({ json: { models: ["new-model"], duration_ms: 1 } });
    });
    await page.getByRole("button", { name: "新增渠道", exact: true }).click();
    const drawer = page.getByRole("dialog", { name: "新增渠道" });
    await fillRequired(drawer, "Unsaved Channel");
    await drawer.getByRole("button", { name: "发现模型", exact: true }).click();
    const discovery = page.getByRole("dialog", { name: "发现模型" });
    await expect(discovery).toBeVisible();
    expect(payloads[0]).toMatchObject({ name: "Unsaved Channel", baseurl: "https://new.example.com/v1", apikey: "new-mock-key" });
    await expect(discovery.getByRole("row").filter({ hasText: "new-model" }).getByRole("checkbox")).toBeChecked();
    await page.screenshot({ path: "../output/playwright/channel-discovery-desktop-verified.png", animations: "disabled" });
    await page.setViewportSize({ width: 390, height: 844 });
    await expect(discovery.locator(".el-dialog")).toHaveClass(/is-fullscreen/);
    await expect(discovery.getByRole("checkbox")).toBeChecked();
    await page.screenshot({ path: "../output/playwright/channel-discovery-mobile-verified.png", animations: "disabled" });
    await page.setViewportSize({ width: 1440, height: 1000 });
    await expect(discovery.getByRole("row").filter({ hasText: "new-model" }).getByRole("checkbox")).toBeChecked();
    await discovery.getByRole("button", { name: "添加到模型映射", exact: true }).click();
    await expect(discovery).toBeHidden();
    await expect(drawer.locator(".el-table").getByRole("textbox").nth(0)).toHaveValue("new-model");
    await drawer.getByRole("button", { name: "批量编辑", exact: true }).click();
    const batch = page.getByRole("dialog", { name: "批量编辑模型映射" });
    await expect(batch.getByRole("textbox")).toHaveValue("new-model,new-model");
    await expect(page.locator(".el-message:visible")).toHaveCount(0);
    await page.screenshot({ path: "../output/playwright/channel-mapping-desktop-verified.png", animations: "disabled" });
    await page.setViewportSize({ width: 390, height: 844 });
    await expect(batch.locator(".el-dialog")).toHaveClass(/is-fullscreen/);
    await expect(batch.getByRole("textbox")).toHaveValue("new-model,new-model");
    await page.screenshot({ path: "../output/playwright/channel-mapping-mobile-verified.png", animations: "disabled" });
    await page.setViewportSize({ width: 1440, height: 1000 });
    await batch.getByRole("textbox").fill("request-model,upstream-model");
    await batch.getByRole("button", { name: "确定", exact: true }).click();
    await expect(batch).toBeHidden();
    await expect(drawer.locator(".el-table").getByRole("textbox").nth(0)).toHaveValue("request-model");
    await expect(drawer.locator(".el-table").getByRole("textbox").nth(1)).toHaveValue("upstream-model");
    expectNoPageIssues(issues);
  });
});

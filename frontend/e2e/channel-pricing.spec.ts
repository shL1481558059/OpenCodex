import { expect, test, type Locator, type Page } from "@playwright/test";
import { expectNoPageIssues, findMenuPage, gotoPage, login, trackPageIssues } from "./helpers";

const channel = {
  id: "primary", name: "主渠道", type: "chat", group_name: "生产", owner_username: "admin",
  baseurl: "https://api.example.com/v1", enabled: true, health_status: "closed", priority: 10,
  models: [{ model: "gpt-4o", upstream_model: "gpt-4o" }], capacity: 8, active_requests: 0,
};
const window = { start: "01:00", end: "06:00", days: [1, 2, 3] };
const globalModel = {
  id: "global-gpt", provider_code: "openai", model_key: "gpt-4o", display_name: "GPT-4o",
  enabled: true, match_type: "exact", catalog: { context_window: 128000 },
  pricing: {
    currency: "USD", enabled: true, time_zone: "Asia/Shanghai", off_peak_windows: [window],
    rules: [
      { billing_item: "input", billing_mode: "per_million_tokens", unit_price: 1, enabled: true,
        off_peak_enabled: true, off_peak_unit_price: 0.5 },
      { billing_item: "output", billing_mode: "per_million_tokens", unit_price: 2, enabled: true },
    ],
  },
};
const initialModels = [
  { request_model: "gpt-4o", upstream_model: "gpt-4o", overridden: false, global_model: globalModel, override_model: null },
  { request_model: "claude", upstream_model: "claude-new", overridden: true, global_model: globalModel,
    override_model: { id: "override-claude", model_key: "claude", display_name: "Custom", catalog: { context_window: 64000 } } },
];

async function setup(page: Page) {
  let models: Array<Record<string, unknown>> = structuredClone(initialModels);
  const writes: Array<Record<string, unknown>> = [];
  const deletes: string[] = [];
  let loads = 0;
  await page.route("**/admin/channels", async route => {
    if (route.request().resourceType() === "document") await route.continue();
    else await route.fulfill({ json: { channels: [channel] } });
  });
  await page.route("**/admin/model-providers", route => route.fulfill({
    json: { providers: [{ id: "openai", code: "openai", name: "OpenAI" }] },
  }));
  await page.route(/\/admin\/channels\/primary\/model-infos(?:\/[^/]+)?$/, async route => {
    const request = route.request();
    if (request.method() === "GET") {
      loads += 1;
      await route.fulfill({ json: { models } });
    } else if (request.method() === "PUT") {
      const payload = request.postDataJSON() as Record<string, unknown>;
      writes.push(payload);
      models = models.map(row => row.request_model === payload.request_model
        ? { ...row, overridden: true, override_model: { id: "override-gpt", ...payload } }
        : row);
      await route.fulfill({ json: { updated: true } });
    } else {
      expect(request.method()).toBe("DELETE");
      deletes.push(new URL(request.url()).pathname);
      models = models.map(row => row.request_model === "claude"
        ? { ...row, overridden: false, override_model: null }
        : row);
      await route.fulfill({ json: { deleted: true } });
    }
  });
  await login(page);
  await gotoPage(page, findMenuPage("channels"));
  const dialog = await openPricing(page);
  await expect(dialog.getByRole("row").filter({ hasText: "claude-new" })).toBeVisible();
  return { dialog, writes, deletes, get loads() { return loads; } };
}

async function openPricing(page: Page) {
  const row = page.getByRole("tabpanel", { name: "原始列表" }).getByRole("row").filter({ hasText: "主渠道" });
  await row.getByRole("button", { name: "更多", exact: true }).click();
  await page.locator(".el-dropdown-menu:visible").getByRole("menuitem", { name: "模型信息", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "模型信息 - 主渠道" });
  await expect(dialog).toBeVisible();
  return dialog;
}

async function openEditor(page: Page, dialog: Locator) {
  await dialog.getByRole("row").filter({ hasText: "gpt-4o" }).getByRole("button", { name: "编辑", exact: true }).click();
  const editor = page.getByRole("dialog", { name: "编辑模型信息 - gpt-4o" });
  await expect(editor).toBeVisible();
  return editor;
}

test.describe("渠道定价", () => {
  test("继承与覆盖跨布局显示一致，恢复后重新加载全局配置", async ({ page }) => {
    const issues = trackPageIssues(page);
    const state = await setup(page);
    const inherited = state.dialog.getByRole("row").filter({ hasText: "gpt-4o" });
    await expect(inherited).toContainText("继承全局");
    await expect(inherited).toContainText("128,000");
    await expect(inherited).toContainText("1 峰 / 0.5 谷");
    await page.setViewportSize({ width: 390, height: 844 });
    const override = state.dialog.locator(".pricing-model-card").filter({ hasText: "claude-new" });
    await expect(override).toContainText("覆盖全局");
    await expect(override).toContainText("64,000");
    const before = state.loads;
    await override.getByRole("button", { name: "恢复默认", exact: true }).click();
    await page.getByRole("button", { name: "确定", exact: true }).click();
    await expect(override).toContainText("继承全局");
    await expect(override).toContainText("128,000");
    expect(state.deletes).toEqual(["/admin/channels/primary/model-infos/override-claude"]);
    expect(state.loads).toBe(before + 1);
    await expect(override.getByRole("button", { name: "恢复默认", exact: true })).toHaveCount(0);
    expectNoPageIssues(issues);
  });

  test("覆盖保存保留 Catalog、模型关系与峰谷计价配置", async ({ page }) => {
    const issues = trackPageIssues(page);
    const state = await setup(page);
    const editor = await openEditor(page, state.dialog);
    await editor.getByLabel("显示名称", { exact: true }).fill("Override Name");
    await editor.getByRole("button", { name: "Catalog JSON", exact: true }).click();
    await editor.locator(".el-collapse-item").filter({ hasText: "Catalog JSON" }).getByRole("textbox")
      .fill('{"context_window":131072,"slug":"override-gpt"}');
    await editor.getByRole("button", { name: "保存", exact: true }).click();
    await expect(editor).toBeHidden();
    expect(state.writes).toHaveLength(1);
    expect(state.writes[0]).toMatchObject({
      request_model: "gpt-4o", upstream_model: "gpt-4o", provider_code: "openai", display_name: "Override Name",
      catalog: { context_window: 131072, slug: "override-gpt" },
      pricing: {
        time_zone: "Asia/Shanghai", off_peak_windows: [window],
        rules: expect.arrayContaining([expect.objectContaining({
          billing_item: "input", unit_price: 1, off_peak_enabled: true, off_peak_unit_price: 0.5,
        })]),
      },
    });
    expect(state.writes[0].capabilities).not.toHaveProperty("v2_agent_simulation");
    const updated = state.dialog.getByRole("row").filter({ hasText: "Override Name" });
    await expect(updated).toContainText("覆盖全局");
    await expect(updated).toContainText("131,072");
    expectNoPageIssues(issues);
  });

  test("编辑打开未改不脏，非法 Catalog 不写入，取消和 X 保持原确认", async ({ page }) => {
    const issues = trackPageIssues(page);
    const state = await setup(page);
    const editor = await openEditor(page, state.dialog);
    await editor.getByRole("button", { name: "取消", exact: true }).click();
    await expect(editor).toBeHidden();
    await expect(page.locator(".el-message-box:visible")).toHaveCount(0);
    await openEditor(page, state.dialog);
    await editor.getByRole("button", { name: "Catalog JSON", exact: true }).click();
    const catalog = editor.locator(".el-collapse-item").filter({ hasText: "Catalog JSON" }).getByRole("textbox");
    await catalog.fill("[]");
    await editor.getByRole("button", { name: "保存", exact: true }).click();
    await expect(page.getByText("Catalog JSON 必须是 JSON 对象", { exact: true })).toBeVisible();
    expect(state.writes).toEqual([]);
    await editor.getByRole("button", { name: "取消", exact: true }).click();
    const box = page.locator(".el-message-box:visible");
    await expect(box).toContainText("放弃未保存的修改？");
    await box.getByRole("button", { name: "继续编辑", exact: true }).click();
    await expect(box).toBeHidden();
    await expect(catalog).toHaveValue("[]");
    await editor.getByRole("button", { name: "关闭此对话框", exact: true }).click();
    await expect(box).toContainText("放弃未保存的修改？");
    await box.getByRole("button", { name: "放弃", exact: true }).click();
    await expect(editor).toBeHidden();
    await state.dialog.getByRole("button", { name: "关闭", exact: true }).click();
    await page.getByRole("menuitem", { name: "请求日志", exact: true }).click();
    await expect(page.getByRole("heading", { name: "请求日志", level: 2 })).toBeVisible();
    await expect(box).toHaveCount(0);
    expectNoPageIssues(issues);
  });

  test("关闭列表取消在途加载，重开不接收旧响应", async ({ page }) => {
    const issues = trackPageIssues(page);
    const state = await setup(page);
    let release!: () => void;
    const held = new Promise<void>(resolve => { release = resolve; });
    await page.route("**/admin/channels/primary/model-infos", async route => {
      await held;
      await route.fulfill({ json: { models: initialModels } });
    });
    const started = page.waitForRequest(request => request.url().endsWith("/model-infos"));
    try {
      await state.dialog.getByRole("button", { name: "刷新", exact: true }).click();
      await started;
      const aborted = page.waitForEvent("requestfailed", {
        predicate: request => request.url().endsWith("/model-infos"),
      });
      await state.dialog.getByRole("button", { name: "关闭", exact: true }).click();
      expect((await aborted).failure()?.errorText).toContain("ERR_ABORTED");
      await expect(state.dialog).toBeHidden();
    } finally {
      release();
    }
    await openPricing(page);
    await expect(state.dialog.getByRole("row").filter({ hasText: "claude-new" })).toBeVisible();
    expectNoPageIssues(issues);
  });
});

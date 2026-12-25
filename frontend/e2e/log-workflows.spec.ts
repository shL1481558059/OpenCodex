import { expect, test, type Page } from "@playwright/test";
import { expectNoPageIssues, findMenuPage, gotoPage, login, trackPageIssues } from "./helpers";

const detail = {
  id: "main-log", request_id: "request-1", request_type: "main", request_status: "completed",
  model: "log-model", upstream_model: "upstream-model", upstream_response_model: "response-model",
  channel_name: "主渠道", status_code: 200, duration_ms: 2000, ttft_ms: 1000, is_stream: 1,
  input_tokens: 20, output_tokens: 10, attempt_count: 2, failed_attempt_count: 1,
  request_headers: '{"X-Log":"value"}', request_body: '{"messages":[]}',
  upstream_request_body: '{"input":[]}', upstream_response_body: '{"output":[]}',
  response_body: '{"choices":[]}', ocr_json: '{"ocr":true}', web_search_json: '{"search":true}',
};

async function setup(page: Page) {
  const queries: URLSearchParams[] = [];
  const contentRequests: Array<{ id: string; type: string }> = [];
  await page.route(/\/logs(?:\?.*)?$/, async route => {
    if (route.request().resourceType() === "document") {
      await route.continue();
      return;
    }
    const query = new URL(route.request().url()).searchParams;
    queries.push(query);
    await route.fulfill({ json: { events: [detail], total: 100, page: Number(query.get("page")), page_size: Number(query.get("page_size")) } });
  });
  await page.route(/\/logs\/(?:main-log|parent-log)(?:\?.*)?$/, async route => {
    const url = new URL(route.request().url());
    const id = url.pathname.endsWith("/parent-log") ? "parent-log" : "main-log";
    const log = id === "parent-log" ? { ...detail, id, request_id: "parent-request" }
      : { ...detail, parent_request_log_id: "parent-log" };
    const type = url.searchParams.get("type") ?? "metadata";
    if (type === "metadata") {
      const {
        request_headers: _requestHeaders,
        request_body: _requestBody,
        upstream_request_body: _upstreamRequestBody,
        upstream_response_body: _upstreamResponseBody,
        response_body: _responseBody,
        ocr_json: _ocrJson,
        web_search_json: _webSearchJson,
        ...metadata
      } = log;
      await route.fulfill({ json: metadata });
      return;
    }
    contentRequests.push({ id, type });
    const content = log[type as keyof typeof detail];
    await route.fulfill({ json: { type, content: content ?? null } });
  });
  await login(page);
  await gotoPage(page, findMenuPage("logs"));
  await expect(page.getByText("log-model", { exact: true }).first()).toBeVisible();
  return { queries, contentRequests };
}

test.describe("日志工作流", () => {
  test("列显隐和顺序保留原边界，跨布局显示同一日志，页大小写入原请求", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { queries } = await setup(page);
    const phase = process.env.READABILITY_LIST_PHASE ?? "after";
    await expect(page.getByRole("columnheader", { name: "请求", exact: true })).toHaveCount(0);
    await page.getByRole("button", { name: "列设置", exact: true }).click();
    const settings = page.locator(".log-column-settings:visible");
    await expect(settings.locator(".log-column-settings__item").first().getByRole("button", { name: "上移", exact: true })).toBeDisabled();
    await settings.getByRole("checkbox", { name: "请求", exact: true }).locator("xpath=ancestor::label").click();
    await expect(page.getByRole("columnheader", { name: "请求", exact: true })).toBeVisible();
    await settings.locator(".log-column-settings__item").filter({ has: page.getByRole("checkbox", { name: "请求", exact: true }) })
      .getByRole("button", { name: "上移", exact: true }).click();
    await expect(page.locator(".el-table__header-wrapper th").first()).toContainText("请求");
    await settings.getByRole("checkbox", { name: "模型", exact: true }).locator("xpath=ancestor::label").click();
    await expect(page.getByRole("columnheader", { name: "模型", exact: true })).toHaveCount(0);
    await settings.getByRole("button", { name: "恢复默认", exact: true }).click();
    await expect(page.getByRole("columnheader", { name: "请求", exact: true })).toHaveCount(0);
    await expect(page.getByRole("columnheader", { name: "模型", exact: true })).toBeVisible();
    await expect(page.locator(".el-table__header-wrapper th").first()).toContainText("时间");
    await page.getByRole("button", { name: "列设置", exact: true }).click();
    await expect(settings).toBeHidden();
    await page.screenshot({ path: `../output/playwright/log-list-desktop-${phase}.png`, animations: "disabled" });
    await page.setViewportSize({ width: 390, height: 844 });
    const card = page.locator(".log-mobile-card");
    await expect(card).toContainText("log-model");
    await expect(card).toContainText("upstream-model");
    await expect(card).toContainText("response-model");
    await expect(card).toContainText("5.0 tok/s");
    await expect(card.getByRole("button", { name: "复制请求 ID", exact: true }).locator("svg")).toHaveCount(1);
    await card.screenshot({ path: `../output/playwright/log-list-mobile-${phase}.png`, animations: "disabled" });
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.locator(".el-pagination .el-select").click();
    await page.getByRole("option", { name: "100条/页", exact: true }).click();
    await expect.poll(() => queries.at(-1)?.get("page_size")).toBe("100");
    await expect.poll(() => queries.at(-1)?.get("page")).toBe("1");
    expectNoPageIssues(issues);
  });

  test("高级筛选草稿不立即查询，成功应用才关闭，桌面和移动保持原字段", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { queries } = await setup(page);
    const phase = process.env.READABILITY_VISUAL_PHASE ?? "after";
    await page.screenshot({ path: `../output/playwright/log-filters-desktop-${phase}.png`, animations: "disabled" });
    await page.getByRole("button", { name: "更多筛选", exact: true }).click();
    const drawer = page.getByRole("dialog", { name: "更多筛选", exact: true });
    await expect(drawer).toBeVisible();
    await expect(drawer.getByText("未选择时默认不含渠道尝试日志", { exact: true })).toBeVisible();
    await expect(drawer.getByRole("textbox", { name: "请求 ID", exact: true })).toHaveCount(0);
    await page.screenshot({ path: `../output/playwright/log-advanced-desktop-${phase}.png`, animations: "disabled" });
    await page.setViewportSize({ width: 390, height: 844 });
    await expect(drawer).toHaveCSS("width", "390px");
    await page.screenshot({ path: `../output/playwright/log-advanced-mobile-${phase}.png`, animations: "disabled" });
    await page.setViewportSize({ width: 1440, height: 1000 });
    const baseline = queries.length;
    const conversation = drawer.getByRole("textbox", { name: "会话键", exact: true });
    await conversation.fill("conversation-filter");
    await expect(drawer.getByText("条件修改后点击“应用筛选”才会刷新列表", { exact: true })).toBeVisible();
    expect(queries).toHaveLength(baseline);
    await drawer.getByRole("button", { name: "关闭此对话框", exact: true }).click();
    await expect(drawer).toBeHidden();
    expect(queries).toHaveLength(baseline);
    await page.getByRole("button", { name: "更多筛选", exact: true }).click();
    await expect(conversation).toHaveValue("conversation-filter");
    await drawer.getByRole("button", { name: "应用筛选", exact: true }).click();
    await expect.poll(() => queries.at(-1)?.get("conversation_key")).toBe("conversation-filter");
    await expect(drawer).toBeHidden();
    await expect(page).toHaveURL(/conversation_key=conversation-filter/);
    expectNoPageIssues(issues);
  });

  test("统计失败保留草稿、旧列表与 URL，重试成功后才关闭高级筛选", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { queries } = await setup(page);
    const previousUrl = page.url();
    let fail = true;
    await page.route(/\/stats(?:\?.*)?$/, async route => {
      await route.fulfill({ status: fail ? 400 : 200, json: fail
        ? { succeeded: false, ErrorCode: "stats_unavailable", ErrorMsg: "统计读取失败" }
        : { summary: {} } });
    });
    await page.getByRole("button", { name: "更多筛选", exact: true }).click();
    const drawer = page.getByRole("dialog", { name: "更多筛选", exact: true });
    const conversation = drawer.getByRole("textbox", { name: "会话键", exact: true });
    await conversation.fill("retry-filter");
    await drawer.getByRole("button", { name: "应用筛选", exact: true }).click();
    await expect(page.getByText("统计读取失败", { exact: true })).toBeVisible();
    await expect(drawer).toBeVisible();
    await expect(conversation).toHaveValue("retry-filter");
    expect(page.url()).toBe(previousUrl);
    await expect(page.getByRole("row").filter({ hasText: "log-model" })).toBeVisible();
    fail = false;
    await drawer.getByRole("button", { name: "应用筛选", exact: true }).click();
    await expect.poll(() => queries.at(-1)?.get("conversation_key")).toBe("retry-filter");
    await expect(drawer).toBeHidden();
    await expect(page).toHaveURL(/conversation_key=retry-filter/);
    expect(issues.pageErrors).toEqual([]);
    expect(issues.consoleErrors).toEqual(["Failed to load resource: the server responded with a status of 400 (Bad Request)"]);
  });

  test("无效自定义时间仍在页面提示，不查询也不关闭高级筛选", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { queries } = await setup(page);
    await page.locator(".log-filter-quick__range .el-select").click();
    await page.getByRole("option", { name: "自定义时间", exact: true }).click();
    const drawer = page.getByRole("dialog", { name: "更多筛选", exact: true });
    const start = drawer.locator(".el-form-item").filter({ hasText: "开始时间" }).locator("input").first();
    const end = drawer.locator(".el-form-item").filter({ hasText: "结束时间" }).locator("input").first();
    await start.fill("2030-01-02 13:00:00");
    await start.press("Enter");
    await end.fill("2030-01-01 13:00:00");
    await end.press("Enter");
    const baseline = queries.length;
    await drawer.getByRole("button", { name: "应用筛选", exact: true }).click();
    await expect(page.getByText("自定义时间范围无效", { exact: true })).toBeVisible();
    await expect(drawer).toBeVisible();
    expect(queries).toHaveLength(baseline);
    expectNoPageIssues(issues);
  });

  test("查询、chip 清除、重置、刷新与页码仍写入原请求和 URL", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { queries } = await setup(page);
    const model = page.getByPlaceholder("全部模型");
    await model.fill("filtered-model");
    await page.getByRole("button", { name: "查询", exact: true }).click();
    await expect.poll(() => queries.at(-1)?.get("model")).toBe("filtered-model");
    await expect(page).toHaveURL(/model=filtered-model/);
    await page.locator(".log-active-filters .el-tag").filter({ hasText: "filtered-model" }).locator(".el-tag__close").click();
    await expect.poll(() => queries.at(-1)?.has("model")).toBe(false);
    await expect(model).toHaveValue("");
    await model.fill("reset-model");
    await page.getByRole("button", { name: "查询", exact: true }).click();
    await expect.poll(() => queries.at(-1)?.get("model")).toBe("reset-model");
    await page.getByRole("button", { name: "重置", exact: true }).click();
    await expect.poll(() => queries.at(-1)?.has("model")).toBe(false);
    const beforeRefresh = queries.length;
    await page.getByRole("button", { name: "刷新", exact: true }).click();
    await expect.poll(() => queries.length).toBeGreaterThan(beforeRefresh);
    await page.locator(".el-pagination .el-pager").getByText("2", { exact: true }).click();
    await expect.poll(() => queries.at(-1)?.get("page")).toBe("2");
    await expect(page).toHaveURL(/page=2/);
    expectNoPageIssues(issues);
  });

  test("详情按当前 Tab 加载内容并保留父日志与 attempt 导航", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { queries, contentRequests } = await setup(page);
    await page.getByRole("button", { name: "详情", exact: true }).first().click();
    const dialog = page.getByRole("dialog", { name: "日志详情", exact: true });
    await expect(dialog).toContainText("request-1");
    await expect(dialog).toContainText("共 2 次");
    await expect(dialog).toContainText("5.0 tok/s");
    await expect(dialog.getByRole("tab")).toHaveCount(7);
    await expect(dialog).toContainText("X-Log");
    expect(contentRequests).toEqual([{ id: "main-log", type: "request_headers" }]);
    await dialog.getByRole("tab", { name: "转换后请求", exact: true }).click();
    await expect(dialog).toContainText("input");
    expect(contentRequests).toEqual([
      { id: "main-log", type: "request_headers" },
      { id: "main-log", type: "upstream_request_body" },
    ]);
    await dialog.getByRole("tab", { name: "请求头", exact: true }).click();
    await expect(dialog).toContainText("X-Log");
    expect(contentRequests).toHaveLength(2);
    await page.screenshot({ path: "../output/playwright/log-detail-desktop.png", fullPage: true, animations: "disabled" });
    await dialog.getByRole("button", { name: "#parent-log", exact: true }).click();
    await expect(dialog).toContainText("parent-request");
    await dialog.getByRole("button", { name: "关闭此对话框", exact: true }).click();
    await expect(dialog).toBeHidden();
    await page.getByRole("button", { name: "详情", exact: true }).first().click();
    await expect(dialog).toContainText("request-1");
    await dialog.getByRole("button", { name: "查看渠道尝试记录", exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect.poll(() => queries.at(-1)?.get("request_type")).toBe("attempt");
    await expect.poll(() => queries.at(-1)?.get("parent_request_log_id")).toBe("main-log");
    expect(queries.at(-1)?.has("request_id")).toBe(false);
    expectNoPageIssues(issues);
  });

  test("移动详情全屏，退场取消在途请求，重开不保留旧错误", async ({ page }) => {
    const issues = trackPageIssues(page);
    await page.setViewportSize({ width: 390, height: 844 });
    await setup(page);
    await expect(page.getByRole("button", { name: "复制请求 ID", exact: true }).locator("svg")).toHaveCount(1);
    await page.getByRole("button", { name: "查看详情", exact: true }).first().click();
    const dialog = page.getByRole("dialog", { name: "日志详情", exact: true });
    await expect(dialog.locator(".el-dialog")).toHaveClass(/is-fullscreen/);
    await expect(dialog).toContainText("request-1");
    await page.screenshot({ path: "../output/playwright/log-detail-mobile.png", animations: "disabled" });
    const bounds = await dialog.locator(".el-dialog").boundingBox();
    expect(bounds?.width).toBe(390);
    expect(bounds?.height).toBe(844);
    await dialog.getByRole("tab", { name: "请求头", exact: true }).scrollIntoViewIfNeeded();
    await expect(dialog).toContainText("X-Log");
    await page.screenshot({ path: "../output/playwright/log-detail-mobile-bottom.png", animations: "disabled" });
    await dialog.getByRole("button", { name: "关闭此对话框", exact: true }).click();
    await expect(dialog).toBeHidden();
    let release!: () => void;
    const gate = new Promise<void>(resolve => { release = resolve; });
    let started = false;
    let aborted = false;
    page.on("requestfailed", request => {
      if (new URL(request.url()).pathname.endsWith("/logs/main-log")) aborted = true;
    });
    await page.route(/\/logs\/main-log(?:\?.*)?$/, async route => {
      started = true;
      await gate;
      await route.fulfill({ json: { ...detail, request_id: "late-request" } });
    });
    await page.getByRole("button", { name: "查看详情", exact: true }).first().click();
    await expect.poll(() => started).toBe(true);
    await dialog.getByRole("button", { name: "关闭此对话框", exact: true }).click();
    await expect.poll(() => aborted).toBe(true);
    release();
    await expect(dialog).toBeHidden();
    await page.unroute(/\/logs\/main-log(?:\?.*)?$/);
    await page.getByRole("button", { name: "查看详情", exact: true }).first().click();
    await expect(dialog).toContainText("request-1");
    await expect(dialog).not.toContainText("late-request");
    expectNoPageIssues(issues);
  });
});

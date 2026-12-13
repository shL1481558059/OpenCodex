import { expect, test, type Page } from "@playwright/test";
import { once } from "node:events";
import { createServer } from "node:http";
import type { AddressInfo } from "node:net";
import { expectNoPageIssues, findMenuPage, gotoPage, login, trackPageIssues } from "./helpers";

const channel = {
  id: "primary", name: "主渠道", owner_username: "admin", group_name: "生产",
  type: "chat", baseurl: "https://api.example.com/v1", priority: 10,
  capacity: 8, active_requests: 2, enabled: true, health_status: "closed",
  headers: {}, compat: {}, models: [{ model: "gpt-4o", upstream_model: "gpt-4o" }],
};

function sse(events: Array<{ event: string; data: unknown }>): string {
  return events.map(({ event, data }) => `event: ${event}\ndata: ${JSON.stringify(data)}\n\n`).join("");
}

async function openBulkDialog(page: Page) {
  await page.getByRole("dialog", { name: "测试连接 - 主渠道" })
    .getByRole("button", { name: "关闭", exact: true }).click();
  const row = page.getByRole("tabpanel", { name: "原始列表" }).getByRole("row").filter({ hasText: "主渠道" });
  await row.locator("label").click();
  await page.getByRole("button", { name: "批量测试", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "批量测试渠道" });
  await expect(dialog).toBeVisible();
  return dialog;
}

test.describe("渠道诊断", () => {
  test.beforeEach(async ({ page }) => {
    await page.route("**/admin/channels", async route => {
      if (route.request().resourceType() === "document") await route.continue();
      else await route.fulfill({ json: { channels: [channel] } });
    });
    await login(page);
    await gotoPage(page, findMenuPage("channels"));
    const row = page.getByRole("tabpanel", { name: "原始列表" }).getByRole("row").filter({ hasText: "主渠道" });
    await row.getByRole("button", { name: "更多", exact: true }).click();
    await page.getByRole("menuitem").filter({ hasText: "测试连接" }).click();
    await expect(page.getByRole("dialog", { name: "测试连接 - 主渠道" })).toBeVisible();
  });

  test("表单写回原请求载荷，SSE 成功与详情正常显示", async ({ page }) => {
    const issues = trackPageIssues(page);
    const payloads: unknown[] = [];
    await page.route("**/test-channel/stream", async route => {
      payloads.push(route.request().postDataJSON());
      await route.fulfill({
        contentType: "text/event-stream",
        body: sse([
          { event: "response.output_text.delta", data: { type: "response.output_text.delta", delta: "诊断完成" } },
          { event: "channel_test.completed", data: {
            status_code: 200, request_model: "custom-model", upstream_model: "upstream-model",
            upstream_response: { output_text: "诊断完成" }, upstream_request: { model: "upstream-model" },
          } },
        ]),
      });
    });
    const dialog = page.getByRole("dialog", { name: "测试连接 - 主渠道" });
    await dialog.getByRole("combobox").locator("input").fill("custom-model");
    await dialog.getByPlaceholder("请输入用于测试连接的提示词").fill("测试提示词");
    await dialog.getByRole("button", { name: "测试连接", exact: true }).click();
    await expect(dialog.getByText("连接测试成功", { exact: true })).toBeVisible();
    await expect(dialog.locator(".channel-test-output")).toHaveText("诊断完成");
    expect(payloads).toEqual([{ channel_id: "primary", model: "custom-model", input: "测试提示词", max_output_tokens: 256 }]);
    await dialog.getByRole("button", { name: "响应详情" }).click();
    await expect(dialog.getByText("上游请求", { exact: true })).toBeVisible();
    await expect(dialog.locator(".channel-test-detail-section").filter({ hasText: "上游请求" })
      .locator("pre")).toContainText('"model": "upstream-model"');
    await dialog.getByRole("button", { name: "关闭", exact: true }).click();
    await expect(dialog).toBeHidden();
    expectNoPageIssues(issues);
  });

  test("移动全屏保留上游错误原文和错误详情", async ({ page }) => {
    const issues = trackPageIssues(page);
    await page.setViewportSize({ width: 390, height: 844 });
    await page.route("**/test-channel/stream", route => route.fulfill({
      contentType: "text/event-stream",
      body: sse([{ event: "channel_test.completed", data: {
        status_code: 502, error: "服务端失败",
        upstream_response: { error: { message: "upstream original error" } },
        error_response: { error: { message: "客户端脱敏错误" } },
      } }]),
    }));
    const dialog = page.getByRole("dialog", { name: "测试连接 - 主渠道" });
    await dialog.getByRole("button", { name: "测试连接", exact: true }).click();
    await expect(dialog.getByText("连接测试失败", { exact: true })).toBeVisible();
    await expect(dialog.locator(".channel-test-output")).toContainText("upstream original error");
    await dialog.getByRole("button", { name: "响应详情" }).click();
    await expect(dialog.getByText("错误响应", { exact: true })).toBeVisible();
    const bounds = await dialog.boundingBox();
    expect(bounds?.width).toBe(390);
    expectNoPageIssues(issues);
  });

  for (const closeButton of ["关闭", "关闭此对话框"]) {
    test(`通过${closeButton}取消在途请求，重新打开没有旧结果`, async ({ page }) => {
      const issues = trackPageIssues(page);
      let release!: () => void;
      const heldResponse = new Promise<void>(resolve => { release = resolve; });
      await page.route("**/test-channel/stream", async route => {
        await heldResponse;
        await route.fulfill({
          contentType: "text/event-stream",
          body: sse([{ event: "channel_test.completed", data: { status_code: 200, upstream_response: { output_text: "迟到结果" } } }]),
        });
      });
      const dialog = page.getByRole("dialog", { name: "测试连接 - 主渠道" });
      const started = page.waitForRequest(request => request.url().endsWith("/test-channel/stream"));
      try {
        await dialog.getByRole("button", { name: "测试连接", exact: true }).click();
        await started;
        await expect(dialog.getByText("正在测试连接", { exact: true })).toBeVisible();
        const aborted = page.waitForEvent("requestfailed", {
          predicate: request => request.url().endsWith("/test-channel/stream"),
        });
        await dialog.getByRole("button", { name: closeButton, exact: true }).click();
        expect((await aborted).failure()?.errorText).toContain("ERR_ABORTED");
        await expect(dialog).toBeHidden();
      } finally {
        release();
      }
      const row = page.getByRole("tabpanel", { name: "原始列表" }).getByRole("row").filter({ hasText: "主渠道" });
      await row.getByRole("button", { name: "更多", exact: true }).click();
      await page.getByRole("menuitem").filter({ hasText: "测试连接" }).click();
      await expect(dialog).toBeVisible();
      await expect(dialog.getByText("迟到结果", { exact: true })).toHaveCount(0);
      await expect(dialog.getByText("连接测试成功", { exact: true })).toHaveCount(0);
      expectNoPageIssues(issues);
    });
  }

  test("批量表单与行模型写回原请求，桌面和移动展示同一结果", async ({ page }) => {
    const issues = trackPageIssues(page);
    const dialog = await openBulkDialog(page);
    const payloads: unknown[] = [];
    await page.route("**/test-channel/stream", async route => {
      payloads.push(route.request().postDataJSON());
      await route.fulfill({
        contentType: "text/event-stream",
        body: sse([{ event: "channel_test.completed", data: {
          status_code: 200, upstream_response: { output_text: "批量完成" },
        } }]),
      });
    });
    await dialog.getByPlaceholder("请输入用于测试连接的提示词").fill("批量提示词");
    await dialog.getByRole("spinbutton").nth(0).fill("128");
    await dialog.getByRole("spinbutton").nth(0).press("Tab");
    await dialog.getByRole("spinbutton").nth(1).fill("2");
    await dialog.getByRole("spinbutton").nth(1).press("Tab");
    await dialog.getByRole("combobox").fill("custom-model");
    await page.getByRole("option", { name: "custom-model", exact: true }).click();
    await dialog.getByRole("button", { name: "开始测试", exact: true }).click();
    await expect(dialog.getByText("成功 1", { exact: true })).toBeVisible();
    await expect(dialog.locator(".bulk-test-output")).toHaveText("批量完成");
    expect(payloads).toEqual([{ channel_id: "primary", model: "custom-model", input: "批量提示词", max_output_tokens: 128 }]);
    await page.setViewportSize({ width: 390, height: 844 });
    await expect(dialog.locator(".bulk-test-card").getByText("主渠道", { exact: true })).toBeVisible();
    await expect(dialog.locator(".bulk-test-card .bulk-test-output")).toHaveText("批量完成");
    await expect(dialog.getByRole("button", { name: "重新测试", exact: true })).toBeVisible();
    expectNoPageIssues(issues);
  });

  for (const action of ["取消测试", "关闭", "关闭此对话框"]) {
    test(`批量运行中遮罩不关闭，${action}中止请求并保持原可见性`, async ({ page }) => {
      const issues = trackPageIssues(page);
      const dialog = await openBulkDialog(page);
      let release!: () => void;
      const heldResponse = new Promise<void>(resolve => { release = resolve; });
      await page.route("**/test-channel/stream", async route => {
        await heldResponse;
        await route.fulfill({
          contentType: "text/event-stream",
          body: sse([{ event: "channel_test.completed", data: {
            status_code: 200, upstream_response: { output_text: "迟到批量结果" },
          } }]),
        });
      });
      const started = page.waitForRequest(request => request.url().endsWith("/test-channel/stream"));
      try {
        await dialog.getByRole("button", { name: "开始测试", exact: true }).click();
        await started;
        await expect(dialog.getByText("测试中 1", { exact: true })).toBeVisible();
        await dialog.click({ position: { x: 2, y: 2 } });
        await expect(dialog).toBeVisible();
        await expect(dialog.getByRole("button", { name: "取消测试", exact: true })).toBeVisible();
        const aborted = page.waitForEvent("requestfailed", {
          predicate: request => request.url().endsWith("/test-channel/stream"),
        });
        await dialog.getByRole("button", { name: action, exact: true }).click();
        expect((await aborted).failure()?.errorText).toContain("ERR_ABORTED");
        if (action === "取消测试") {
          await expect(dialog).toBeVisible();
          await expect(dialog.getByText("取消 1", { exact: true })).toBeVisible();
          await dialog.getByRole("button", { name: "关闭", exact: true }).click();
        }
        await expect(dialog).toBeHidden();
      } finally {
        release();
      }
      await page.getByRole("button", { name: "批量测试", exact: true }).click();
      await expect(dialog).toBeVisible();
      await expect(dialog.getByText("等待 1", { exact: true })).toBeVisible();
      await expect(dialog.getByText("迟到批量结果", { exact: true })).toHaveCount(0);
      expectNoPageIssues(issues);
    });
  }

  for (const mode of ["单项", "批量"]) {
    test(`${mode}读取 SSE 正文后取消会断开真实 HTTP 流`, async ({ page }) => {
      const issues = trackPageIssues(page);
      const dialog = mode === "批量"
        ? await openBulkDialog(page)
        : page.getByRole("dialog", { name: "测试连接 - 主渠道" });
      let disconnected!: () => void;
      const peerClosed = new Promise<void>(resolve => { disconnected = resolve; });
      // 保持响应未结束，用服务端 close 事件观察真实 reader/传输取消。
      const server = createServer((_request, response) => {
        response.writeHead(200, {
          "Content-Type": "text/event-stream",
          "Access-Control-Allow-Origin": "*",
        });
        response.write(sse([{ event: "response.output_text.delta", data: {
          type: "response.output_text.delta", delta: "流中输出",
        } }]));
        response.once("close", disconnected);
      });
      server.listen(0, "127.0.0.1");
      await once(server, "listening");
      const { port } = server.address() as AddressInfo;
      try {
        await page.route("**/test-channel/stream", route => route.continue({
          url: `http://127.0.0.1:${port}/test-channel/stream`,
        }));
        await dialog.getByRole("button", { name: mode === "批量" ? "开始测试" : "测试连接", exact: true }).click();
        await expect(dialog.locator(mode === "批量" ? ".bulk-test-output" : ".channel-test-output")).toHaveText("流中输出");
        await dialog.getByRole("button", { name: mode === "批量" ? "取消测试" : "关闭", exact: true }).click();
        await peerClosed;
        if (mode === "批量") {
          await expect(dialog).toBeVisible();
          await expect(dialog.getByText("取消 1", { exact: true })).toBeVisible();
          await dialog.getByRole("button", { name: "关闭", exact: true }).click();
        }
        await expect(dialog).toBeHidden();
        expectNoPageIssues(issues);
      } finally {
        server.closeAllConnections();
        await new Promise<void>((resolve, reject) => {
          server.close(error => error ? reject(error) : resolve());
        });
      }
    });
  }
});

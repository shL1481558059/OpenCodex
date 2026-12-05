import { chromium, type FullConfig } from "@playwright/test";

/**
 * 预热 + 环境自检。
 *
 * 1) 确认被测应用确实代理到 mock API（而不是本地真实后端），否则用例会出现
 *    难以诊断的串行失败——尤其是复用了本地已在 5174 上的 vite 时。
 * 2) 提前加载一次登录页，让 Vite 完成依赖预构建（element-plus / echarts 较大），
 *    避免第一条用例把超时预算耗在冷启动上。
 */
const APP_PORT = process.env.E2E_APP_PORT ?? "5174";

export default async function globalSetup(config: FullConfig): Promise<void> {
  const baseURL = config.projects[0]?.use?.baseURL;
  if (!baseURL) throw new Error("playwright config 缺少 baseURL");

  const probe = await fetch(`${baseURL}/admin/setup/status`, {
    headers: { accept: "application/json" },
  }).catch((error: unknown) => {
    throw new Error(`应用未就绪（${baseURL}）：${String(error)}`);
  });
  const body = (await probe.json()) as {
    Data?: { system_settings?: { admin_url?: string } };
  };
  const adminUrl = body.Data?.system_settings?.admin_url ?? "";
  if (!adminUrl.includes(`:${APP_PORT}`)) {
    throw new Error(
      `被测应用没有指向 mock API（期望 admin_url 含 :${APP_PORT}，实际 "${adminUrl}"）。\n` +
        "请先停掉占用 5174 的其它 vite 进程，或换端口：E2E_APP_PORT=5175 E2E_MOCK_PORT=18100 npm run test:e2e",
    );
  }

  const browser = await chromium.launch();
  try {
    const page = await browser.newPage({ baseURL });
    await page.goto("/admin/login", { waitUntil: "load", timeout: 120_000 });
    await page.getByRole("button", { name: "登录", exact: true }).waitFor({ timeout: 120_000 });
  } finally {
    await browser.close();
  }
}

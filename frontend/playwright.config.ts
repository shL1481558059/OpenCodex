import { defineConfig, devices } from "@playwright/test";

/**
 * E2E 冒烟配置。
 *
 * 刻意避开本地常驻的 5173（dev）/ 8443（真实后端）：
 * - mock API server：127.0.0.1:18099
 * - vite dev server：127.0.0.1:5174，VITE_BACKEND_ORIGIN 指向 mock
 *
 * 两个进程都由 Playwright 的 webServer 数组负责启动和回收，本地与 CI 行为一致。
 * 报告与 raw 产物统一写到仓库根目录的 `.tmp/playwright`（根 .gitignore 已忽略 .tmp/），
 * 这样本地跑完不会给工作区新增未跟踪文件。
 */
const MOCK_PORT = Number(process.env.E2E_MOCK_PORT ?? 18099);
const APP_PORT = Number(process.env.E2E_APP_PORT ?? 5174);
const APP_ORIGIN = `http://127.0.0.1:${APP_PORT}`;
const MOCK_ORIGIN = `http://127.0.0.1:${MOCK_PORT}`;

export default defineConfig({
  testDir: "./e2e",
  // mock server 的 node:test 契约测试（npm test 会跑）不是 Playwright 用例，避免被误发现。
  testIgnore: ["**/mock-api-server.test.mjs"],
  globalSetup: "./e2e/global-setup.ts",
  // 冒烟用例串行执行：共享同一个 mock server 与 vite dev server，顺序更可诊断。
  fullyParallel: false,
  workers: 1,
  forbidOnly: Boolean(process.env.CI),
  retries: process.env.CI ? 1 : 0,
  timeout: 45_000,
  expect: { timeout: 10_000 },
  reporter: [
    ["list"],
    ["html", { outputFolder: "../.tmp/playwright/report", open: "never" }],
  ],
  outputDir: "../.tmp/playwright/results",
  use: {
    baseURL: APP_ORIGIN,
    ignoreHTTPSErrors: true,
    viewport: { width: 1440, height: 1000 },
    actionTimeout: 15_000,
    navigationTimeout: 30_000,
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    video: "off",
  },
  projects: [
    {
      name: "chromium",
      use: { ...devices["Desktop Chrome"], viewport: { width: 1440, height: 1000 } },
    },
  ],
  webServer: [
    {
      command: "node e2e/mock-api-server.mjs",
      url: `${MOCK_ORIGIN}/__mock__/health`,
      reuseExistingServer: !process.env.CI,
      timeout: 30_000,
      env: { MOCK_API_PORT: String(MOCK_PORT), MOCK_APP_PORT: String(APP_PORT) },
    },
    {
      command: `npx vite --host 127.0.0.1 --port ${APP_PORT} --strictPort`,
      url: `${APP_ORIGIN}/admin/`,
      reuseExistingServer: !process.env.CI,
      timeout: 120_000,
      env: { VITE_BACKEND_ORIGIN: MOCK_ORIGIN },
    },
  ],
});

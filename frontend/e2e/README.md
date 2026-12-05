# 前端 E2E 冒烟

基于 Playwright + mock API server 的管理台端到端冒烟，覆盖登录、路由守卫、权限、
8 个菜单页面、深链接刷新和关键弹窗交互，并断言页面 **无 console error / pageerror**。

## 与其它环境的关系

| 进程 | 地址 | 说明 |
|---|---|---|
| mock API server | `http://127.0.0.1:18099` | `e2e/mock-api-server.mjs`，返回 ApiOpResult 信封 |
| vite dev server | `http://127.0.0.1:5174` | `VITE_BACKEND_ORIGIN` 指向 mock |

两者都由 `playwright.config.ts` 的 `webServer` 数组自动拉起和回收，
**不会**占用本地常驻的 5173（开发态）与 8443（真实后端），也不需要真实后端/数据库。

## 本地运行

```bash
cd frontend
npm run test:e2e          # 首次会按需启动 mock + vite，结束后自动关闭
```

- 已安装但不完整时：`npx playwright install chromium`
- 端口被占用时换端口：
  `E2E_APP_PORT=5175 E2E_MOCK_PORT=18100 npm run test:e2e`
- 调试单个用例：`npx playwright test e2e/auth.spec.ts --headed`
- 查看失败 trace：`npx playwright show-trace ../.tmp/playwright/results/<case>/trace.zip`
- 报告与 raw 产物输出在仓库根 `.tmp/playwright/`（已被根 `.gitignore` 忽略）。

`global-setup.ts` 会先探测被测应用是否真的代理到 mock（`system_settings.admin_url`
必须指向 5174）：若本地 5174 上是别的 vite，会直接给出清晰报错而不是一堆用例超时。

## CI

`.github/workflows/frontend-checks.yml` 在 `frontend/**` 变更的 PR/push 上触发：

- `quality` job：`npm ci` → `npm run lint` → `npm run typecheck` → `npx tsc -p e2e/tsconfig.json` → `npm test` → `npm run build`
- `e2e` job：`npm ci` → `npx playwright install --with-deps chromium` → `npm run test:e2e`，失败时上传 Playwright 报告

`CI=true` 时 `reuseExistingServer` 关闭，两个 webServer 必定由 Playwright 新起，
保证 CI 里不会误连到别的进程。

## 文件

| 文件 | 作用 |
|---|---|
| `mock-api-server.mjs` | mock API（含 SSE、cookie 会话、setup 流程开关） |
| `mock-api-server.test.mjs` | mock 自身契约测试（`node --test` 会跑） |
| `helpers.ts` | 登录、路径断言、控制台错误采集、菜单页面清单 |
| `global-setup.ts` | 预热 vite + 校验指向 mock |
| `auth.spec.ts` | 登录/登出/redirect/权限/初始化流程 |
| `admin-smoke.spec.ts` | 菜单遍历、深链接刷新、关键抽屉/弹窗交互 |
| `tsconfig.json` | e2e 单独的类型检查配置 |

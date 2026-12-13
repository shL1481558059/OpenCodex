# 前端架构说明

本文件定义 OpenCodex 管理台（`frontend/`）重构后的目标结构、边界规则和验证方式。
重构采用**逐页迁移**：既有业务行为、接口、权限和主要视觉表现保持不变，页面按模块迁入新结构。

## 1. 技术栈与原则

- Vue 3 Composition API + TypeScript（`allowJs` 渐进迁移）+ Vite
- Vue Router（history 模式，`BASE_URL = /admin/`）
- Pinia（跨页面客户端状态）
- TanStack Vue Query（已接入模块的服务端数据读取/缓存；其余模块沿现有数据 composable 渐进迁移）
- Element Plus（按组件注册）、ECharts（按能力注册）、Tauri（桌面端）

四条硬性原则：

1. **按业务域划分模块**，不把组件、请求、状态分别堆在全局目录。
2. **区分四类状态**：服务端数据、跨页面客户端状态、页面草稿、URL 状态各有唯一事实来源。
3. **页面负责组合**：请求、业务转换、实时连接、图表生命周期、展示各有边界。
4. **边界有效**：类型、单元/组件测试、路由守卫和依赖方向约束，而不只是移动文件。

## 2. 目录结构

```
frontend/src/
  main.ts                  # 入口，只调用 bootstrap
  app/                     # 应用级装配，不放业务
    bootstrap.ts           # createApp / pinia / router / query / 主题 / 401 处理
    App.vue                # config-provider + 启动加载态 + RouterView
    layouts/AdminLayout.vue# 外壳：头部、菜单、移动端抽屉、子路由出口
    router/                # routes / guards / url 归一化 / 元信息类型
    stores/theme.ts        # 主题（跨页面客户端状态）
    plugins/               # Element Plus 按组件注册
    query-client.ts        # QueryClient 默认策略
    views/                 # 应用级页面（初始化失败、404）
  modules/                 # 业务域模块
    auth/                  # 登录、初始化、会话 store
    dashboard/             # 仪表盘：统计查询、图表、实时流
    channels/              # 渠道：列表、编辑、模型发现、诊断、运行时 SSE
    logs/                  # 请求日志：筛选、分页、详情、实时刷新
    model-catalog/         # 模型目录 + 共享模型编辑器
    web-search/            # Web Search 配置
    access-keys/           # 访问 Key
    users/                 # 用户管理
    system-settings/       # 系统设置（视觉转移、代理、服务）
  shared/                  # 无业务语义的通用能力
    http/client.ts         # 统一 HTTP 客户端
    realtime/sseClient.js  # 统一 SSE 客户端（含 node:test）
    platform/tauriBackend.ts
    utils/                 # clipboard / download / datetime / async 作用域
    composables/           # useMediaQuery 等
    components/            # 通用展示组件
  styles/                  # 全局样式（tokens / base / shell / 共享业务样式）
```

模块内部约定：

```
modules/<domain>/
  api/          # 领域 API：只做 URL/参数/返回类型，一个端点一个函数
  state/        # 纯业务状态与转换函数（无 Vue、可直接 node:test）
  composables/  # Vue 组合式逻辑：请求编排、草稿、实时流、权限派生
  components/   # 领域内复用组件
  views/        # 路由页面，只负责组合
```

## 3. 启动与路由

1. `main.ts` -> `app/bootstrap.ts` 创建 app、Pinia、Router、QueryClient，注册 Element Plus，初始化主题，挂载。
2. 首个路由守卫 `await session.init()`：读取 `/setup/status`（必要时读 `/session`）。
3. 守卫按顺序处理：初始化失败 -> `/init-error`；需要初始化 -> `/setup`；未登录 -> `/login?redirect=`；
   权限不足 -> `/dashboard`。
4. 菜单由 `meta.menu` 派生，权限由 `meta.superadminOnly` 声明；**不允许**在页面里另写一份可见性判断。
5. 页面标题由 `meta.title` 在 `afterEach` 统一设置。
6. 会话过期：HTTP 客户端收到 401 触发全局处理器，清空 session 并带 redirect 跳转登录。

新增页面步骤：`routes.ts` 增加子路由（带 `meta.title`/`meta.menu`/`meta.superadminOnly`），
组件放到对应模块 `views/`。不要再使用 `activeTab + v-if`。

## 4. 状态分层

| 状态类型 | 唯一事实来源 | 放置位置 | 典型例子 |
|---|---|---|---|
| 服务端数据 | 已接入模块使用 Query 缓存；其他模块使用领域数据 composable 的已提交快照 | `modules/*/api` + 领域 data composable / `useQuery` | dashboard Query；渠道、日志与目录数据快照 |
| 跨页面客户端状态 | Pinia store | `app/stores`、`modules/*/stores` | 登录态、主题、权限 |
| 页面草稿/瞬时 UI | 组件或 composable 内的 ref/reactive | `modules/*/composables` | 编辑表单、抽屉开关、筛选草稿 |
| 可分享的视图状态 | URL（route query/param） | 路由 + 序列化函数（带单测） | 日志页码/筛选、仪表盘时间范围 |

规则：

- **草稿和已提交数据分离**：表单编辑只改草稿；保存成功后使用服务端返回的数据回填「已提交」状态。
- **禁止先改已提交状态再保存**：任何乐观更新必须有失败回滚，或改为「保存成功后再应用」。
- **列表刷新不覆盖草稿**：刷新列表只替换服务端数据；正在编辑的草稿保持。
- **URL 状态必须可序列化/可恢复**：筛选等复杂对象用显式 `parseXxxQuery`/`toXxxQuery` 纯函数，便于测试。
- Query 只用于已接入模块的服务端数据；不要把 Query 缓存当成本地 UI 状态的中转站。
- **渐进接入**：当前生产 `useQuery` 位于 dashboard；其他模块保持已有请求取消、动作代次和原子快照，
  不为满足目标结构强行全站接入 Query。同一模块的服务端数据不能同时由 Query 和另一份可变快照独立管理。
- **账号隔离**：Query key 必须包含账号作用域（如 `session.queryScopeKey`）；退出登录、401 失效或切换账号时，
  `app/query-client.ts` 注册的回调会取消在途查询并清空缓存，避免上一账号的数据展示给新账号。
- **原子提交**：同一视图的多个关联请求（如日志列表 + 统计）必须全部成功后才统一写入页面状态；
  任一失败保留上一份完整快照，由上层回滚筛选/URL。
- **动作代次**：连续翻页/筛选等可被后续动作取代的提交必须带动作代次；被取代的请求不提交 URL、不参与回滚。
  失败时回滚到「最后一次成功提交的快照」，不能把尚未成功的中间请求当作回滚基线。

## 5. HTTP 客户端

统一从 `@/shared/http/client` 导入 `request`：

```ts
import { request, buildQuery, HttpError } from "@/shared/http/client";

export interface ChannelSummary { id: string; name: string }

export function listChannels(): Promise<ChannelSummary[]> {
  return request("/channels");
}

export function getChannelRuntime(ids: string[], signal?: AbortSignal): Promise<unknown> {
  return request(`/channels/runtime`, { query: { ids: ids.join(",") }, signal });
}
```

约定：

- 领域 API 模块不得返回 `any`；至少声明响应接口（未知结构可先用 `unknown` + 局部收窄）。
- `body` 传普通对象会自动 JSON 序列化；表单编码请显式传 `URLSearchParams` 字符串与 `Content-Type`。
- 成功响应（2xx）体解析失败必须抛 `HttpError`（code `INVALID_RESPONSE`），不得当作 null 成功返回；
  错误响应体损坏时保留 HTTP 状态与状态文案。
- 失败抛 `HttpError`：`status`、`code`、`isUnauthorized`、`isForbidden`、`isNetworkError` 可用。
- **不要**吞掉错误后继续执行成功分支；错误提示与状态回滚要成对出现。
- 请求参数放 `query` 选项，不要手工拼接字符串（`buildQuery` 会跳过空值）。

## 6. 取消、竞态与实时连接

- 用户动作可被下一次动作替代（切换测试对象、重新筛选、关闭详情、离开页面）时，必须使用
  `AbortController` 或 `shared/utils/async.ts` 的 `createRequestScope()`，并把 `signal` 传入请求。
- 仅取消还不够：异步回调落地前用 `createGenerationGuard()` 或请求作用域判断是否仍是当前代次，
  防止「取消不生效但响应已到」覆盖新状态。
- SSE 必须使用 `@/shared/realtime/sseClient`；组件卸载、弹窗关闭、页面切换时调用 `stop()`。
- 启动 SSE 之前若需要先拉取列表，用「先 request 后启动流」的显式顺序，并用代次/active 判断防止旧响应把流启动在已关闭的界面上。
- 定时器、事件监听、图表实例必须在卸载时释放（`onBeforeUnmount`）。

## 7. 表单、复制、导入导出

- 复制：`@/shared/utils/clipboard` 的 `copyText`，提示文案由调用方负责。
- 下载：`@/shared/utils/download` 的 `downloadJson`/`downloadText`/`downloadCsv`。
- 时间：`@/shared/utils/datetime` 的 `formatUnixSeconds`/`formatUnixMillis`。
- 导入文件：先 `file.text()` 解析 -> 预览/校验状态机 -> 用户确认 -> 正式提交；解析失败不得改动已提交数据。
- 保存成功后才显示成功提示并回填；失败保留用户输入并提示错误。
- **未保存变更保护**：路由离开使用 `@/shared/composables/useUnsavedChanges`（脏状态确认 + `beforeunload`）；
  可编辑弹窗/抽屉通过 `before-close` 与取消按钮统一确认「放弃未保存的修改？」。脏判定必须基于打开时的快照比较，
  不能「打开弹窗就拦截」；保存成功或正常关闭后重置快照。
- **认证失效必须放行**：导航目标为 `meta.public`（登录/初始化/错误页）时不触发草稿确认，避免退出或 401 后
  被困在已失效的受保护页面。注销前通过全局脏状态注册表先确认放弃草稿（`confirmDiscardAllUnsavedChanges`），
  取消则保持登录。
- **弹窗关闭统一**：X/遮罩/Esc/取消按钮必须走同一确认函数；注销等非路由动作也要先检查全局脏状态。
- **关闭隔离**：提交中的弹窗禁止关闭（或关闭后让提交代次失效），迟到响应不得推进下一次打开的弹窗状态；
  取消前端请求不等于后端回滚，UI 不得把它当成已撤销。
- **SSE 行结束符**：自定义流解析必须同时支持 LF/CRLF/CR，且要在**跨 chunk** 时保留末尾未决的 CR
  （不能先转成 LF，否则下一块开头的 LF 会产生伪空行，令事件名丢失）。回归测试必须覆盖事件名与终态
  （如 `channel_test.error` 跨块后仍为 error），不能只断言 data。见 `modules/channels/state/channelTestStream.test.js`。

## 8. 测试与质量门禁

| 层次 | 工具 | 位置 | 命令 |
|---|---|---|---|
| 纯业务逻辑 | `node:test` | `modules/*/state/*.test.js` | `npm run test:unit` |
| HTTP/组合式/组件 | Vitest + happy-dom + @vue/test-utils | `src/**/*.spec.ts` | `npm run test:component` |
| 端到端 | Playwright + mock API server | `e2e/*.spec.ts` | `npm run test:e2e` |
| 类型 | vue-tsc | `tsconfig.json` | `npm run typecheck` |
| 静态检查 | ESLint（flat config） | 全仓库 | `npm run lint` |
| 构建 | Vite | `dist/admin` | `npm run build` |

全部门禁：`npm run check`。

2026-12-05 基线：`node --test` 13 个文件（12 个 `src/**/*.test.js` + 1 个 e2e mock 契约测试）/ 110 用例；
`vitest run` 57 个文件 / 440 用例；`playwright test` 15 用例（mock API，端口 5174/18099；含未保存保护与 401/注销导航回归）；
`vue-tsc --noEmit` 0 error；`eslint . --max-warnings 0` 0 warning。

类型迁移策略：**新文件必须是 TypeScript**；既有超大 SFC 允许暂时保留 JS `<script setup>`，
但迁移该页面时，新增的 api/state/composables 必须为 TS，并优先把纯逻辑抽到可测模块。

## 9. 依赖方向

- `shared` 不得 import `app` 或 `modules`。
- `app` 可以 import 任意模块的公开入口。
- 模块之间默认不互相 import；确需复用时通过对方模块公开入口（`index.ts`）并在此登记。
  - 已登记：`channels` -> `model-catalog/components/ModelEditorForm.vue`、`ModelTierEditor.vue`（共享模型编辑器，props/emits 契约冻结）。
  - 已登记：`channels` -> `model-catalog/state/modelEditorState.js`、`pricingOffPeak.js`（只读复用计费/峰谷纯函数，导出名与扩展名冻结）。
- `views` 可以被 `app/router` import；`views` 不得 import 其它 `views`。

## 10. 页面约定（迁移完成后）

- 页面**不得**通过 prop 接收 `api`/`isSuperadmin`/`currentUser`/`active`：
  - HTTP 直接 import 领域 api 模块；
  - 权限用 `useSessionStore().isSuperadmin`；
  - 当前用户用 `useSessionStore().user`；
  - 页面可见性由路由挂载/卸载表达（离开路由即卸载，实时连接随之停止）。
- `app/router/routes.ts` 只声明路径、组件与元信息，不再注入运行时 props。
- 新增/修改页面不得改动后端、`.env`、数据库或未登记的其他模块目录。
- 共享模型编辑器暂时保留「响应式 draft prop」交互；其 props/emits 契约冻结，
  `vue/no-mutating-props` 在该文件上暂时关闭，后续以 defineModel/emit 迁移时一并解决。

## 11. 迁移状态（2026-12-05）

| 模块 | 状态 | 备注 |
|---|---|---|
| auth（登录/初始化/会话） | 已迁移 | store + 路由守卫 + 401 处理 |
| 应用外壳与路由 | 已迁移 | AdminLayout + meta 菜单/权限，history 深链 |
| dashboard | 已迁移 | Query + 图表生命周期 + 两条 SSE；时间范围入 URL |
| channels | 已迁移 | 领域 API + 4 组组合式；诊断取消/SSE 顺序修复 |
| logs | 已迁移 | 筛选/分页 URL 状态、请求取消、SSE 生命周期 |
| model-catalog | 已迁移 | 分页/筛选入 URL；共享模型编辑器契约冻结 |
| web-search | 已迁移 | 已提交配置/草稿分离，保存失败回滚 |
| access-keys / users | 已迁移 | 复用 shared utils 与可注入 composable |
| system-settings | 已迁移 | 视觉转移/代理/服务三组组合式 |
| 全局 CSS 治理 | 已迁移 | tokens/base/shell/业务/overlays/responsive 拆分 |

## 12. 已知缺口与后续工作

- 无前端错误采集/上报；无视觉回归截图比对门禁；E2E 使用 mock API，不作为真实后端联调证据。
- 未保存保护覆盖主要编辑弹窗/抽屉与路由离开；浏览器刷新依赖原生 `beforeunload`，没有跨页草稿持久化或恢复。
- 可访问性自动化（axe 等）未接入；chunk/首屏性能预算未冻结。
- TypeScript 为渐进迁移：dashboard/auth/app 的 SFC 已为 `<script setup lang="ts">`；
  其余 7 个业务页面与共享模型编辑器仍保留 JS `<script setup>`，但新增 api/state/composables 均为 TS；
  后续可按页面把展示层脚本继续迁到 TS。
- `deploy-dev.yml`/`desktop-release.yml` 未接入前端检查；前端门禁在独立 workflow（`frontend-checks.yml`）。
- E2E mock server 属于测试夹具，新增接口时需在 `frontend/e2e/mock-api-server.mjs` 补最小响应。

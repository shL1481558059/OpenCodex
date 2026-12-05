# OpenCodex Proxy

轻量协议中转服务，当前迁移运行时为 .NET 10 / ASP.NET Core，提供：

- `/v1/responses`
- `/v1/chat/completions`
- `/v1/messages`
- 管理接口：`/session`、`/login`、`/logout`、`/channels`、`/api-keys`、`/users`、`/logs`、`/stats`、`/web-search` 等

运行时依赖尽量少：ASP.NET Core、SQLite 和内置 HTTP 客户端。旧 Python 后端已移除；行为追溯以 Git 历史和 `.NET` 测试为准。

`/v1/responses` 支持 Codex CLI 使用的 HTTP SSE 与 Responses WebSocket。WebSocket 会在同一连接内保存 Responses 上下文，后续 `response.create` 只上传新增 input；上游为 Responses 时还可选择上下文池，把完整历史留在代理侧并仅向上游发送 delta。

## 本地运行

```bash
cp .env.example .env
mkdir -p logs
dotnet dev-certs https --trust
DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH" dotnet run --launch-profile OpenCodex.Api --project opencodex_proxy/src/Presentation/OpenCodex.Api/OpenCodex.Api.csproj
```

后端本地监听 `https://localhost:8443`。`.env` 管系统配置和超级管理员账号密码；.NET 运行时会读取当前目录 `.env`，环境变量仍优先。渠道配置、普通用户和访问 API Key 通过管理接口写入 SQLite。

管理台前端：

```bash
npm --prefix frontend install
npm --prefix frontend run dev -- --host 127.0.0.1 --port 5173
```

访问 `http://127.0.0.1:5173/admin/`。前端开发服务器会把浏览器里的 `/admin/login`、`/admin/channels` 等请求转发到后端真实接口 `/login`、`/channels` 等；直接调用后端 API 时不要加 `/admin` 或 `/admin/api` 前缀。

管理台使用 history 路由（`/admin/dashboard`、`/admin/channels` 等），刷新或直接打开深链接由 Vite 的文档导航旁路与 .NET 的 `/admin` fallback 处理。前端目录结构与状态/测试约定见 [`frontend/ARCHITECTURE.md`](frontend/ARCHITECTURE.md)。

前端质量门禁（在仓库根目录执行）：

```bash
npm run check:frontend    # lint + typecheck + 单元/组件测试 + 构建
npm run test:frontend     # node:test（纯逻辑）+ vitest（组合式/组件）
```

E2E 冒烟使用 Playwright 自带的 mock API（不依赖本地后端），单独执行：

```bash
npm --prefix frontend run test:e2e
```

## `.env`

```env
OPENCODEX_ADMIN_USERNAME=admin
OPENCODEX_ADMIN_PASSWORD=change-me
OPENCODEX_DB_PROVIDER=sqlite
OPENCODEX_DB_CONNECTION_STRING=Data Source=logs/opencodex.db
OPENCODEX_REDIS_CONNECTION=
OPENCODEX_REDIS_PREFIX=opencodex
OPENCODEX_CACHE_DEFAULT_TTL_SECONDS=300
OPENCODEX_DEFAULT_TIMEOUT=120
OPENCODEX_ADMIN_COOKIE_DAYS=30
OPENCODEX_SECRET_KEY=change-me-session-secret
OPENCODEX_DATA_PROTECTION_KEYS_PATH=logs/opencodex.keys
OPENCODEX_OCR_CACHE_DIR=ocr-cache
OPENCODEX_MODEL_CATALOG_SYNC_URL=
TZ=Asia/Shanghai
```

### 协议转换与容量预算

协议转换与容量预算不再有独立的 JSON 参数文件，全部通过 `.env` 中的 `ProtocolConversion__*` 键提供，完整清单与逐项说明见 [`.env.example`](.env.example)。这些键**全部必填**：缺失、非数字或越界都会让进程启动失败，没有代码默认值、不会自动截断，也不会回退到旧配置。

读取规则：进程环境变量优先（容器可注入同名键），否则读取工作目录下的 `.env`；路径可用 `OPENCODEX_DOTENV_PATH` 显式指定。进程内只读取一次，修改后需重启生效。

其中两个是功能级总预算：`ProtocolConversion__MaxRequestBodyBytes` 是一次完整解码请求的统一上限（HTTP、客户端 WebSocket 首条与后续、上游请求共用）；`ProtocolConversion__SnapshotStoreMaxBytes` 是历史与审计证据共享存储的总配额。旧的 `OpenCodex:MaxRequestBodyMb`、`OPENCODEX_MAX_REQUEST_BODY_MB`、`MultiAgent:ClientWebSocketCache`、`ProxyAuditSpool:MaxBodyBytes/MaxTotalBytes/MaxFiles` 现在是明确的启动迁移错误。

`OPENCODEX_ADMIN_USERNAME` 和 `OPENCODEX_ADMIN_PASSWORD` 是环境变量超级管理员。超级管理员不能通过管理接口降级或删除，密码以环境变量为准；普通用户只能由超级管理员创建、停用和重置密码。

数据库通过 `OPENCODEX_DB_PROVIDER`（`sqlite` 或 `postgres`）和 `OPENCODEX_DB_CONNECTION_STRING` 配置，本地开发默认使用 SQLite。`OPENCODEX_REDIS_CONNECTION` 留空则降级为纯进程内缓存；启用后鉴权/路由/定价缓存走两级，亲和/容量/熔断走跨实例共享，`OPENCODEX_REDIS_PREFIX` 和 `OPENCODEX_CACHE_DEFAULT_TTL_SECONDS` 分别控制 Redis Key 前缀与默认缓存 TTL。`OPENCODEX_OCR_CACHE_DIR` 是 OCR 中间缓存目录。`OPENCODEX_MODEL_CATALOG_SYNC_URL` 是模型目录同步地址，留空使用内置默认地址。

管理台登录态现在是持久化认证 Cookie，默认有效期 30 天，并开启滑动续期。`OPENCODEX_ADMIN_COOKIE_DAYS` 可调整有效期。

`OPENCODEX_SECRET_KEY` 用于派生 DataProtection 的应用名，把不同实例的认证数据隔离开；登录 Cookie 的加密密钥本身由 DataProtection 生成并通过 `OPENCODEX_DATA_PROTECTION_KEYS_PATH` 持久化。生产环境不要使用示例默认值，并确保密钥目录挂载到持久化存储，否则容器重建后仍会要求重新登录。

开发时不要混用 `http://127.0.0.1:5173/admin/` 和 `https://localhost:8443/admin/`。这两个入口属于不同站点，浏览器不会共享登录 Cookie，看起来就像“总是掉登录”。

## 用户与访问 API Key

先调用 `/login` 登录，或通过管理台登录。登录后：

- 超级管理员可以查看和管理所有用户、所有渠道、所有访问 API Key 元数据和所有请求日志。
- 普通用户只能查看和管理自己的渠道、自己的访问 API Key 和自己的请求日志。
- Web Search 处理模式只对超级管理员开放配置：
  - `模拟`：拦截上游 `web_search` 工具调用，并使用代理配置的 Tavily Key 执行。
  - `转换`：默认模式，像 `apply_patch` 工具和 Responses 自定义工具一样转换给上游。
  - `关闭`：移除请求里的 `web_search` 工具及相关 `tool_choice` / `include`。
  普通用户不能配置，且只有 `模拟` 模式会触发本地 Tavily 调用。

调用 `/v1/responses`、`/v1/chat/completions`、`/v1/messages` 必须携带管理接口创建的访问 API Key：

```http
Authorization: Bearer ocx_...
```

访问 API Key 是 OpenCodex Proxy 的调用凭证，不是上游模型服务的 Key。它只在创建成功时显示一次明文，数据库只保存哈希；停用或删除后立即不能继续调用。后端会按这个 Key 识别用户，并且只在该用户自己的渠道中路由请求。普通用户没有启用渠道时会返回 `no enabled channels configured`，不会回退使用超级管理员渠道。

上游模型服务 Key 仍然放在渠道配置的 `apikey` 或自定义 headers 中。代理不会把客户端传入的访问 API Key 透传给上游；需要上游认证时使用 `auth_mode=config` 并在渠道里配置上游 Key。

日志展示等级：

- `BASIC`：时间、等级、路径、入口协议、模型、渠道、状态码、耗时、错误摘要。
- `DEBUG`：增加上游模型、兼容规则、脱敏参数、上游错误摘要。
- `TRACE`：增加脱敏后的请求和响应正文片段，仅建议本地临时排障。

所有日志展示都会脱敏 `Authorization`、`api_key`、`apikey`、`x-api-key`、cookie 和密码。

## Docker

```bash
docker buildx build --platform linux/amd64 -t shl148155/opencodexp:ocxp --push .
docker pull shl148155/opencodexp:ocxp
docker run --rm \
  --platform linux/amd64 \
  --env-file .env \
  -v "$PWD/logs:/app/logs" \
  shl148155/opencodexp:ocxp
```

完整部署步骤见 [DEPLOYMENT.md](DEPLOYMENT.md)。

## Tauri 桌面包

桌面版使用 Tauri 承载窗口，并把 .NET 后端作为 sidecar 启动。首次打开会进入初始化页，创建超级管理员并选择仅本地访问或局域网访问。

```bash
npm install
npm --prefix frontend install
npm run desktop:prepare
npm run desktop:build
```

`desktop:prepare` 会构建前端、复制管理台静态文件到 Tauri resources，并按当前平台发布 self-contained .NET sidecar。`desktop:build` 需要本机已安装 Rust/Cargo。

## Codex CLI

Codex CLI 会通过 `/v1/responses` 使用 `stream=true` 和工具调用。代理支持 Responses SSE 与 WebSocket，并按渠道服务类型自动转换到上游协议；入口协议和渠道服务类型不一致时不需要额外配置。

临时隔离测试示例：

```toml
model = "mimo-v2.5-pro"
model_provider = "opencodex-local"
approval_policy = "never"
sandbox_mode = "workspace-write"

[model_providers.opencodex-local]
name = "OpenCodex Local Proxy"
base_url = "<OpenCodex Proxy 地址>/v1"
env_key = "OPENCODEX_ACCESS_API_KEY"
wire_api = "responses"
supports_websockets = true
requires_openai_auth = false
```

其中 `OPENCODEX_ACCESS_API_KEY` 是通过 `/api-keys` 或管理台创建的访问 Key。Windhub、OpenAI 或其他上游服务的 Key 应配置在对应渠道的 `apikey` 字段中，不再作为客户端调用代理的环境变量。

开启 `supports_websockets = true` 后，Codex 会复用一条 `GET /v1/responses` WebSocket 连接，并在工具结果续轮时通过 `previous_response_id` 只发送新增项。上游 Responses 渠道的 `compat.ws_mode` 支持 `auto`、`context_pool`、`passthrough`、`off`，默认 `auto`；完整行为、隔离规则、失效回退和限制见 [Responses WebSocket 方案](doc/responses-websocket.md)。

Windhub 的 `mimo-v2.5-pro` 建议通过管理接口把服务类型配置为 `messages`，并放在渠道列表首位。上游协议严格由渠道的服务类型决定：配置为 `chat` 就走 `/v1/chat/completions`，配置为 `responses` 就走 `/v1/responses`，配置为 `messages` 就走 `/v1/messages`。实测其 `chat` 渠道文本请求可用，但工具结果续轮会因上游 `reasoning_content` 校验返回 400 或偶发 500；`messages` 渠道在保留 thinking block 后可完成工具调用闭环。

## 模型目录同步

模型信息页的「导入」下拉提供「同步最新模型」与「覆盖已有模型」两项，从一份集中维护的远端 JSON 拉取模型目录。同步地址通过环境变量 `OPENCODEX_MODEL_CATALOG_SYNC_URL` 配置（留空使用内置默认地址 `https://ocxpmodel.shldev.me/model-catalog.json`），管理台不可修改。详见 `prd/10-admin-console.md` 14.4.1 节。

## 测试

```bash
DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH" dotnet test opencodex_proxy/OpenCodex.sln
```

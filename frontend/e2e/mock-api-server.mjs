/**
 * E2E 冒烟用的 mock API server。
 *
 * 只服务管理台冒烟测试需要的最小只读数据：响应保持后端 ApiOpResult 信封
 * `{ succeeded, ErrorCode, ErrorMsg, Data }`，页面据此走与真实后端一致的解包逻辑。
 * 启动方式（由 playwright.config.ts 的 webServer 自动调用）：
 *   node e2e/mock-api-server.mjs
 *
 * 会话是「无状态 cookie」：`mock_auth=1` 表示已登录，`mock_role` 控制角色
 * （superadmin / user），`mock_setup=required` 模拟首次初始化尚未完成。
 * 这样每个 Playwright browser context 天然隔离，不需要服务端共享状态。
 */
import { createServer } from "node:http";
import { fileURLToPath } from "node:url";
import path from "node:path";

export const DEFAULT_MOCK_PORT = 18099;

const ADMIN_USERNAME = "admin";
const ADMIN_PASSWORD = "change-me";
const VIEWER_USERNAME = "viewer";

/**
 * 应用端口：vite dev server 的端口（与 playwright.config.ts 的 baseURL 一致）。
 * 单独抽出来是因为 system_settings.admin_url 会被前端展示，需要指向被测应用本身。
 */
const APP_PORT = Number(process.env.MOCK_APP_PORT ?? 5174);

const SETTINGS = Object.freeze({
  access_mode: "localhost",
  bind_host: "127.0.0.1",
  port: APP_PORT,
  managed_by_desktop: false,
  restart_required: false,
  admin_url: `http://127.0.0.1:${APP_PORT}/admin/`,
});

const WEB_SEARCH_CONFIG = Object.freeze({
  mode: "convert",
  strict: true,
  providers: ["keenable", "tavily"],
  default_key_usage_limit: 1000,
  keys: [],
});

function nowIso() {
  return new Date().toISOString();
}

/** 后端统一成功信封。 */
function envelope(data) {
  return { Data: data, ErrorCode: 0, ErrorMsg: null, succeeded: true };
}

/** 后端统一失败信封。 */
function failure(code, message) {
  return { ErrorCode: code, ErrorMsg: message, succeeded: false };
}

function summary() {
  return {
    request_count: 0,
    success_count: 0,
    recent_1h_request_count: 0,
    input_tokens: 0,
    cached_tokens: 0,
    output_tokens: 0,
    total_tokens: 0,
    recent_1h_tokens: 0,
    cost: 0,
    recent_1h_cost: 0,
    cost_cny: 0,
    cost_usd: 0,
    recent_1h_cost_cny: 0,
    recent_1h_cost_usd: 0,
    rpm: 0,
    tpm: 0,
  };
}

function statsPayload(range = "1h") {
  const end = new Date();
  const start = new Date(end.getTime() - 60 * 60 * 1000);
  return {
    range,
    start: start.toISOString().slice(0, 19),
    end: end.toISOString().slice(0, 19),
    granularity_minutes: 1,
    currency_rate: 7.25,
    summary: summary(),
    points: [],
    model_distribution: [],
    error_distribution: [],
  };
}

function sessionUser(role) {
  if (role === "user") {
    return { user_id: "mock-user-1", username: VIEWER_USERNAME, role: "user", enabled: true };
  }
  return { user_id: "mock-admin-1", username: ADMIN_USERNAME, role: "superadmin", enabled: true };
}

function parseCookies(header) {
  const cookies = {};
  if (!header) return cookies;
  for (const part of header.split(";")) {
    const index = part.indexOf("=");
    if (index === -1) continue;
    const key = part.slice(0, index).trim();
    const value = part.slice(index + 1).trim();
    if (key) cookies[key] = decodeURIComponent(value);
  }
  return cookies;
}

function readAuth(cookies) {
  const authenticated = cookies.mock_auth === "1";
  return {
    authenticated,
    role: authenticated && cookies.mock_role === "user" ? "user" : "superadmin",
  };
}

function sessionPayload(cookies) {
  const { authenticated, role } = readAuth(cookies);
  return envelope({
    authenticated,
    user: authenticated ? sessionUser(role) : null,
  });
}

function sessionCookieHeaders(role) {
  return [
    "mock_auth=1; Path=/; HttpOnly; SameSite=Lax",
    `mock_role=${role}; Path=/; HttpOnly; SameSite=Lax`,
    "mock_setup=; Path=/; Max-Age=0; HttpOnly; SameSite=Lax",
  ];
}

const CLEAR_COOKIE_HEADERS = [
  "mock_auth=; Path=/; Max-Age=0; HttpOnly; SameSite=Lax",
  "mock_role=; Path=/; Max-Age=0; HttpOnly; SameSite=Lax",
  "mock_setup=; Path=/; Max-Age=0; HttpOnly; SameSite=Lax",
];

function sendJson(res, status, payload, extraHeaders = {}) {
  const body = JSON.stringify(payload);
  res.writeHead(status, {
    "Content-Type": "application/json; charset=utf-8",
    "Content-Length": Buffer.byteLength(body),
    "Cache-Control": "no-store",
    ...extraHeaders,
  });
  res.end(body);
}

function sendEnvelope(res, data, extraHeaders = {}) {
  sendJson(res, 200, envelope(data), extraHeaders);
}

function readBody(req) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    req.on("data", (chunk) => chunks.push(chunk));
    req.on("end", () => resolve(Buffer.concat(chunks).toString("utf8")));
    req.on("error", reject);
  });
}

/**
 * 长连接 SSE：先补一帧业务事件（让页面的实时区块有数据），再周期心跳保鲜。
 * 空流 + heartbeat 是页面明确容忍的最小形态。
 */
function openSse(req, res, route) {
  res.writeHead(200, {
    "Content-Type": "text/event-stream; charset=utf-8",
    "Cache-Control": "no-cache, no-transform",
    Connection: "keep-alive",
    "X-Accel-Buffering": "no",
  });
  res.write("retry: 2000\n\n");

  const writeEvent = (name, payload) => {
    if (res.writableEnded) return;
    try {
      res.write(`event: ${name}\ndata: ${JSON.stringify(payload)}\n\n`);
    } catch {
      // 客户端已断开，交由 close 回调清理。
    }
  };

  if (route.event) writeEvent(route.event, route.payload());

  const timer = setInterval(() => writeEvent("heartbeat", {}), route.heartbeatMs ?? 5000);
  timer.unref?.();

  const cleanup = () => clearInterval(timer);
  req.on("close", cleanup);
  res.on("close", cleanup);
}

const SSE_ROUTES = new Map([
  [
    "/monitor/active-channels/stream",
    {
      event: "queue",
      payload: () => ({ generated_at: nowIso(), channels: [] }),
    },
  ],
  [
    "/monitor/recent-errors/stream",
    {
      event: "errors",
      payload: () => [],
    },
  ],
  [
    "/channels/runtime/stream",
    {
      event: "runtime",
      payload: () => ({ channels: [] }),
    },
  ],
  // 日志页只在收到 logs 事件时刷新，冒烟场景只发心跳，避免无意义的重复请求。
  ["/logs/stream", { event: null }],
]);

/** GET 只读接口：路径（不含 query） -> 数据载荷。 */
const GET_ROUTES = new Map([
  ["/channels", () => ({ channels: [] })],
  ["/channels/runtime", () => ({ channels: [] })],
  ["/model-providers", () => ({ providers: [] })],
  ["/model-infos", () => ({ models: [] })],
  ["/api-keys", () => ({ keys: [] })],
  ["/users/options", () => [{ id: ADMIN_USERNAME, name: ADMIN_USERNAME }]],
  ["/web-search", () => ({ ...WEB_SEARCH_CONFIG })],
  ["/system-settings", () => ({ ...SETTINGS })],
  [
    "/system-settings/proxy-settings",
    () => ({ settings: { usd_cny_rate: "7.25", intercept_probe_requests: "false" } }),
  ],
  [
    "/system-settings/vision-transfer",
    () => ({ owner_username: ADMIN_USERNAME, configured: false, primary: null, fallback: null, updated_at: 0 }),
  ],
  [
    "/system-settings/vision-transfer/candidates",
    () => ({ owner_username: ADMIN_USERNAME, candidates: [] }),
  ],
  ["/logs", () => ({ events: [], total: 0, page: 1, page_size: 50 })],
  ["/log-filter-options", () => ({})],
  ["/stats", () => statsPayload()],
  ["/stats/summary", () => summary()],
  ["/stats/timeseries", () => []],
  ["/stats/model-distribution", () => []],
  ["/stats/error-distribution", () => []],
  ["/monitor/active-channels", () => ({ generated_at: nowIso(), channels: [] })],
  ["/monitor/recent-errors", () => []],
]);

function unhandled(message) {
  if (process.env.MOCK_QUIET === "1") return;
  process.stderr.write(`[mock-api] ${message}\n`);
}

async function handleRequest(req, res) {
  const url = new URL(req.url ?? "/", "http://127.0.0.1");
  const pathname = url.pathname;
  const method = (req.method ?? "GET").toUpperCase();
  const cookies = parseCookies(req.headers.cookie);

  if (pathname === "/__mock__/health") {
    sendJson(res, 200, { ok: true });
    return;
  }

  if (method === "GET" && SSE_ROUTES.has(pathname)) {
    openSse(req, res, SSE_ROUTES.get(pathname));
    return;
  }

  if (method === "GET" && pathname === "/setup/status") {
    const needsSetup = cookies.mock_setup === "required";
    sendEnvelope(res, {
      setup_required: needsSetup,
      has_users: !needsSetup,
      environment_superadmin_configured: !needsSetup,
      system_settings: { ...SETTINGS },
    });
    return;
  }

  if (method === "POST" && pathname === "/setup") {
    const body = await readBody(req);
    let payload;
    try {
      payload = body ? JSON.parse(body) : {};
    } catch {
      sendJson(res, 400, failure(400, "invalid json body"));
      return;
    }
    const username = String(payload.username ?? "").trim();
    const password = String(payload.password ?? "");
    if (!username || !password) {
      sendJson(res, 400, failure(400, "用户名和密码不能为空"));
      return;
    }
    sendJson(
      res,
      200,
      envelope({
        session: { authenticated: true, user: sessionUser("superadmin") },
        system_settings: { ...SETTINGS },
        model_catalog_sync: null,
      }),
      { "Set-Cookie": sessionCookieHeaders("superadmin") },
    );
    return;
  }

  if (method === "GET" && pathname === "/session") {
    sendJson(res, 200, sessionPayload(cookies), { "Cache-Control": "no-store" });
    return;
  }

  if (method === "POST" && pathname === "/login") {
    const body = await readBody(req);
    const form = new URLSearchParams(body);
    const username = form.get("username") ?? "";
    const password = form.get("password") ?? "";
    if (username === ADMIN_USERNAME && password === ADMIN_PASSWORD) {
      sendJson(res, 200, sessionPayload({ mock_auth: "1", mock_role: "superadmin" }), {
        "Set-Cookie": sessionCookieHeaders("superadmin"),
      });
      return;
    }
    if (username === VIEWER_USERNAME && password === ADMIN_PASSWORD) {
      sendJson(res, 200, sessionPayload({ mock_auth: "1", mock_role: "user" }), {
        "Set-Cookie": sessionCookieHeaders("user"),
      });
      return;
    }
    sendJson(res, 401, failure(401, "用户名或密码错误"), {
      "Set-Cookie": CLEAR_COOKIE_HEADERS,
    });
    return;
  }

  if (method === "POST" && pathname === "/logout") {
    sendJson(res, 200, envelope(null), { "Set-Cookie": CLEAR_COOKIE_HEADERS });
    return;
  }

  if (method === "GET" && pathname === "/users") {
    const { role } = readAuth(cookies);
    const users = [sessionUser("superadmin"), ...(role === "user" ? [sessionUser("user")] : [])];
    // 与后端一致：/users 返回 { users: [...] }。
    sendEnvelope(res, {
      users: users.map((user) => ({
        username: user.username,
        role: user.role,
        enabled: user.enabled,
        created_at: 1700000000,
        updated_at: 1700000000,
      })),
    });
    return;
  }

  if (method === "GET" && pathname === "/model-catalog/export") {
    sendJson(res, 200, {
      type: "model_catalog",
      version: 2,
      exported_at: nowIso(),
      providers: [],
      models: [],
    });
    return;
  }

  if (method === "GET" && GET_ROUTES.has(pathname)) {
    sendEnvelope(res, GET_ROUTES.get(pathname)());
    return;
  }

  // 兜底：已知写接口与未覆盖的只读接口都返回成功信封，避免冒烟出现 404 噪音；
  // 同时打印路径便于发现 mock 缺口（可用 MOCK_QUIET=1 静默）。
  if (method === "GET") {
    unhandled(`unhandled GET ${pathname}`);
    sendEnvelope(res, {});
    return;
  }
  unhandled(`unhandled ${method} ${pathname}`);
  sendEnvelope(res, {});
}

/** 创建（尚未 listen 的）mock server，便于测试直接引用。 */
export function createMockApiServer() {
  return createServer((req, res) => {
    handleRequest(req, res).catch((error) => {
      unhandled(`request failed: ${error instanceof Error ? error.message : String(error)}`);
      if (res.headersSent) {
        res.end();
        return;
      }
      sendJson(res, 500, failure(500, "mock server error"));
    });
  });
}

export function startMockApiServer(port = Number(process.env.MOCK_API_PORT ?? DEFAULT_MOCK_PORT)) {
  const server = createMockApiServer();
  return new Promise((resolve, reject) => {
    server.once("error", reject);
    server.listen(port, "127.0.0.1", () => resolve(server));
  });
}

const invokedDirectly =
  process.argv[1] !== undefined &&
  fileURLToPath(import.meta.url) === path.resolve(process.argv[1]);

if (invokedDirectly) {
  const server = await startMockApiServer();
  const address = server.address();
  const port = typeof address === "object" && address ? address.port : DEFAULT_MOCK_PORT;
  process.stdout.write(`[mock-api] listening on http://127.0.0.1:${port}\n`);

  const shutdown = () => {
    server.closeAllConnections?.();
    server.close(() => process.exit(0));
  };
  process.on("SIGINT", shutdown);
  process.on("SIGTERM", shutdown);
}


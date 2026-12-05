import assert from "node:assert/strict";
import { after, before, test } from "node:test";
import { createMockApiServer } from "./mock-api-server.mjs";

/**
 * mock API server 自身的最小契约测试：保证信封、登录态 cookie、SSE 与兜底行为
 * 不会在后续改动中悄悄退化（node --test 全仓回归会覆盖到）。
 */
let server;
let baseUrl;

before(async () => {
  server = createMockApiServer();
  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  baseUrl = `http://127.0.0.1:${server.address().port}`;
});

after(async () => {
  server.closeAllConnections?.();
  await new Promise((resolve) => server.close(resolve));
});

function readEnvelope(body) {
  assert.equal(typeof body, "object");
  assert.ok(body !== null);
  assert.equal(typeof body.succeeded, "boolean");
  assert.ok("ErrorCode" in body);
  assert.ok("ErrorMsg" in body);
  return body;
}

test("健康检查返回 ok", async () => {
  const response = await fetch(`${baseUrl}/__mock__/health`);
  assert.equal(response.status, 200);
  assert.deepEqual(await response.json(), { ok: true });
});

test("setup/status 使用 ApiOpResult 信封且默认已初始化", async () => {
  const response = await fetch(`${baseUrl}/setup/status`);
  assert.equal(response.status, 200);
  const body = readEnvelope(await response.json());
  assert.equal(body.succeeded, true);
  assert.equal(body.Data.setup_required, false);
  assert.equal(body.Data.has_users, true);
});

test("未登录会话返回 authenticated=false", async () => {
  const response = await fetch(`${baseUrl}/session`);
  const body = readEnvelope(await response.json());
  assert.deepEqual(body.Data, { authenticated: false, user: null });
});

test("错误密码登录返回 401 失败信封", async () => {
  const response = await fetch(`${baseUrl}/login`, {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: new URLSearchParams({ username: "admin", password: "wrong" }).toString(),
  });
  assert.equal(response.status, 401);
  const body = readEnvelope(await response.json());
  assert.equal(body.succeeded, false);
  assert.equal(body.ErrorCode, 401);
});

test("admin 登录后可读取会话，logout 后会话失效", async () => {
  const loginResponse = await fetch(`${baseUrl}/login`, {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: new URLSearchParams({ username: "admin", password: "change-me" }).toString(),
  });
  assert.equal(loginResponse.status, 200);
  const cookie = loginResponse.headers
    .getSetCookie()
    .map((item) => item.split(";")[0])
    .join("; ");
  assert.match(cookie, /mock_auth=1/);

  const sessionResponse = await fetch(`${baseUrl}/session`, { headers: { cookie } });
  const sessionBody = readEnvelope(await sessionResponse.json());
  assert.equal(sessionBody.Data.authenticated, true);
  assert.equal(sessionBody.Data.user.role, "superadmin");

  const logoutResponse = await fetch(`${baseUrl}/logout`, {
    method: "POST",
    headers: { cookie },
  });
  assert.equal(logoutResponse.status, 200);
  const cleared = logoutResponse.headers.getSetCookie().join("; ");
  assert.match(cleared, /mock_auth=;/);
});

test("viewer 登录得到普通用户角色", async () => {
  const loginResponse = await fetch(`${baseUrl}/login`, {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: new URLSearchParams({ username: "viewer", password: "change-me" }).toString(),
  });
  const cookie = loginResponse.headers
    .getSetCookie()
    .map((item) => item.split(";")[0])
    .join("; ");
  const sessionResponse = await fetch(`${baseUrl}/session`, { headers: { cookie } });
  const body = readEnvelope(await sessionResponse.json());
  assert.equal(body.Data.user.role, "user");
});

test("SSE 端点返回 text/event-stream 且首帧可读", async () => {
  const controller = new AbortController();
  try {
    const response = await fetch(`${baseUrl}/monitor/active-channels/stream`, {
      signal: controller.signal,
    });
    assert.equal(response.status, 200);
    assert.match(response.headers.get("content-type") ?? "", /text\/event-stream/);
    const reader = response.body.getReader();
    const chunk = await reader.read();
    const text = new TextDecoder().decode(chunk.value);
    assert.match(text, /event: queue/);
    await reader.cancel();
  } finally {
    controller.abort();
  }
});

test("未覆盖的只读接口返回成功信封而非 404（避免控制台噪音）", async () => {
  const response = await fetch(`${baseUrl}/not-mocked/endpoint`);
  assert.equal(response.status, 200);
  const body = readEnvelope(await response.json());
  assert.equal(body.succeeded, true);
});

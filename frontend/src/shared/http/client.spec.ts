import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  HttpError,
  buildQuery,
  request,
  resolveApiPrefix,
  resolveApiUrl,
  setUnauthorizedHandler,
} from "./client";

function jsonResponse(body: unknown, init: ResponseInit = {}): Response {
  return new Response(JSON.stringify(body), {
    status: 200,
    headers: { "content-type": "application/json" },
    ...init,
  });
}

describe("buildQuery", () => {
  it("忽略空值并按后端习惯拼接", () => {
    expect(buildQuery({ page: 1, keyword: "", missing: null, unknown: undefined })).toBe("?page=1");
    expect(buildQuery({ items: ["a", "b"] })).toBe("?items=a%2Cb");
    expect(buildQuery({})).toBe("");
  });
});

describe("resolveApiUrl", () => {
  it("开发态带 /admin 前缀，生产态同源", () => {
    const devPrefix = resolveApiPrefix(true, "/admin/");
    expect(devPrefix).toBe("/admin");
    expect(resolveApiUrl("/session", undefined, devPrefix)).toBe("/admin/session");
    expect(resolveApiUrl("setup/status", { a: 1 }, devPrefix)).toBe("/admin/setup/status?a=1");
    expect(resolveApiPrefix(false, "/admin/")).toBe("");
  });
});

describe("request", () => {
  beforeEach(() => {
    vi.stubGlobal("fetch", vi.fn());
  });
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("解包 ApiOpResult 信封并返回 Data", async () => {
    vi.mocked(fetch).mockResolvedValue(
      jsonResponse({ succeeded: true, ErrorCode: 0, ErrorMsg: "", Data: { ok: 1 } }),
    );
    await expect(request("/demo")).resolves.toEqual({ ok: 1 });
  });

  it("没有信封时原样返回", async () => {
    vi.mocked(fetch).mockResolvedValue(jsonResponse({ plain: true }));
    await expect(request("/demo")).resolves.toEqual({ plain: true });
  });

  it("失败时抛出带状态码和业务码的 HttpError", async () => {
    vi.mocked(fetch).mockResolvedValue(
      jsonResponse(
        { succeeded: false, ErrorCode: 7, ErrorMsg: "没权限" },
        { status: 403, statusText: "Forbidden" },
      ),
    );
    const error = await request("/demo").catch((value: unknown) => value);
    expect(error).toBeInstanceOf(HttpError);
    expect((error as HttpError).status).toBe(403);
    expect((error as HttpError).isForbidden).toBe(true);
    expect((error as HttpError).code).toBe("7");
    expect((error as HttpError).message).toBe("没权限");
  });

  it("401 触发全局处理器但请求仍然失败", async () => {
    const handler = vi.fn();
    setUnauthorizedHandler(handler);
    vi.mocked(fetch).mockResolvedValue(
      jsonResponse({ succeeded: false, ErrorCode: 401, ErrorMsg: "未登录" }, { status: 401 }),
    );
    await expect(request("/demo")).rejects.toBeInstanceOf(HttpError);
    expect(handler).toHaveBeenCalledTimes(1);
    setUnauthorizedHandler(null);
  });

  it("网络失败抛出 status=0 的 HttpError", async () => {
    vi.mocked(fetch).mockRejectedValue(new TypeError("Failed to fetch"));
    const error = await request("/demo").catch((value: unknown) => value);
    expect(error).toBeInstanceOf(HttpError);
    expect((error as HttpError).isNetworkError).toBe(true);
  });

  it("取消请求保留 AbortError 原样抛出", async () => {
    const abortError = new DOMException("aborted", "AbortError");
    vi.mocked(fetch).mockRejectedValue(abortError);
    await expect(request("/demo")).rejects.toBe(abortError);
  });

  it("普通对象请求体自动序列化为 JSON", async () => {
    vi.mocked(fetch).mockResolvedValue(jsonResponse({ ok: true }));
    await request("/demo", { method: "POST", body: { name: "n" } });
    const [, init] = vi.mocked(fetch).mock.calls[0];
    expect(init?.body).toBe('{"name":"n"}');
    expect(new Headers(init?.headers).get("content-type")).toContain("application/json");
  });

  it("200 但 JSON 损坏时拒绝请求，不能当作 null 成功返回", async () => {
    vi.mocked(fetch).mockResolvedValue(
      new Response("{broken-json", {
        status: 200,
        statusText: "OK",
        headers: { "content-type": "application/json" },
      }),
    );
    const error = await request("/demo").catch((value: unknown) => value);
    expect(error).toBeInstanceOf(HttpError);
    expect((error as HttpError).status).toBe(200);
    expect((error as HttpError).code).toBe("INVALID_RESPONSE");
    expect((error as HttpError).message).toContain("响应格式异常");
  });

  it("200 的空 JSON 体按无数据处理", async () => {
    vi.mocked(fetch).mockResolvedValue(
      new Response("", { status: 200, headers: { "content-type": "application/json" } }),
    );
    await expect(request("/demo")).resolves.toBeNull();
  });

  it("错误状态 + 损坏响应体仍保留 HTTP 状态", async () => {
    vi.mocked(fetch).mockResolvedValue(
      new Response("not-json", {
        status: 502,
        statusText: "Bad Gateway",
        headers: { "content-type": "application/json" },
      }),
    );
    const error = await request("/demo").catch((value: unknown) => value);
    expect(error).toBeInstanceOf(HttpError);
    expect((error as HttpError).status).toBe(502);
    expect((error as HttpError).code).toBe("502");
    expect((error as HttpError).message).toBe("Bad Gateway");
  });

  it("非 JSON 的 200 文本响应原样返回", async () => {
    vi.mocked(fetch).mockResolvedValue(
      new Response("plain text", { status: 200, headers: { "content-type": "text/plain" } }),
    );
    await expect(request("/demo")).resolves.toBe("plain text");
  });
});

export interface RequestOptions extends Omit<RequestInit, "body"> {
  /** 请求体。传入普通对象时自动序列化为 JSON。 */
  body?: BodyInit | object | null;
  /** 查询参数。值为 null/undefined/空字符串时忽略，数组以逗号连接。 */
  query?: Record<string, unknown>;
}

/** 后端统一响应信封（`ApiOpResult`），错误码字段由服务端显式命名。 */
export interface ApiEnvelope<T = unknown> {
  succeeded?: boolean;
  ErrorCode?: number | string;
  ErrorMsg?: string;
  Data?: T;
}

/**
 * 带状态码与业务错误码的请求错误。
 *
 * 旧实现只抛出 `Error(message)`，调用方无法区分 401/403/断网/业务失败。
 * 这里保留 message 文案兼容现有 `error.message` 用法，同时补充结构化字段。
 */
export class HttpError extends Error {
  override readonly name = "HttpError";
  readonly status: number;
  readonly code: string;
  readonly url: string;
  readonly payload: unknown;

  constructor(
    message: string,
    init: { status: number; code?: string; url: string; payload?: unknown },
  ) {
    super(message);
    this.status = init.status;
    this.code = init.code ?? String(init.status);
    this.url = init.url;
    this.payload = init.payload;
  }

  get isUnauthorized(): boolean {
    return this.status === 401;
  }

  get isForbidden(): boolean {
    return this.status === 403;
  }

  get isNetworkError(): boolean {
    return this.status === 0;
  }
}

export function isAbortError(error: unknown): boolean {
  return (
    (error instanceof DOMException && error.name === "AbortError") ||
    (typeof error === "object" && error !== null && (error as { name?: string }).name === "AbortError")
  );
}

export function toErrorMessage(error: unknown): string {
  if (error instanceof Error) return error.message;
  return String(error);
}

/** 解析 API 前缀：开发态由 Vite 代理 /admin/*，生产态同源直连。 */
export function resolveApiPrefix(
  dev: boolean = import.meta.env?.DEV ?? false,
  baseUrl: string = import.meta.env?.BASE_URL ?? "/",
): string {
  if (!dev) return "";
  return baseUrl.replace(/\/$/, "");
}

export function buildQuery(params: Record<string, unknown> = {}): string {
  const search = new URLSearchParams();
  for (const [key, raw] of Object.entries(params)) {
    if (raw === null || raw === undefined || raw === "") continue;
    const value = Array.isArray(raw) ? raw.join(",") : String(raw);
    search.set(key, value);
  }
  const query = search.toString();
  return query ? `?${query}` : "";
}

export function resolveApiUrl(
  path: string,
  query?: Record<string, unknown>,
  prefix: string = resolveApiPrefix(),
): string {
  const normalizedPath = path.startsWith("/") ? path : `/${path}`;
  return `${prefix}${normalizedPath}${query ? buildQuery(query) : ""}`;
}

let unauthorizedHandler: (() => void) | null = null;

/** 注册全局 401 处理器（会话过期时统一跳登录）。 */
export function setUnauthorizedHandler(handler: (() => void) | null): void {
  unauthorizedHandler = handler;
}

function isPlainRequestBody(body: unknown): body is Record<string, unknown> {
  if (!body || typeof body !== "object") return false;
  const tag = Object.prototype.toString.call(body);
  return tag === "[object Object]";
}

function normalizeOptions(options: RequestOptions): RequestInit {
  const { query: _query, headers, body, ...rest } = options;
  const normalized: RequestInit = { ...rest };
  if (isPlainRequestBody(body)) {
    normalized.body = JSON.stringify(body);
    normalized.headers = { "Content-Type": "application/json", ...(headers ?? {}) };
  } else {
    normalized.body = body as BodyInit | null | undefined;
    normalized.headers = { "Content-Type": "application/json", ...(headers ?? {}) };
  }
  return normalized;
}

function extractMessage(data: unknown, response: Response): string {
  if (typeof data === "string" && data.length > 0) return data;
  if (data && typeof data === "object") {
    const record = data as Record<string, unknown>;
    if (typeof record.ErrorMsg === "string" && record.ErrorMsg.length > 0) return record.ErrorMsg;
    const nestedError = record.error as { message?: unknown } | string | undefined;
    if (typeof nestedError === "string" && nestedError.length > 0) return nestedError;
    if (nestedError && typeof nestedError === "object" && typeof nestedError.message === "string") {
      return nestedError.message;
    }
  }
  return response.statusText || `请求失败（HTTP ${response.status}）`;
}

function extractCode(data: unknown, status: number): string {
  if (data && typeof data === "object" && "ErrorCode" in data) {
    return String((data as { ErrorCode: unknown }).ErrorCode);
  }
  return String(status);
}

/** 解包后端统一信封；非信封响应原样返回。 */
function unwrapEnvelope<T>(data: unknown): T {
  if (
    data &&
    typeof data === "object" &&
    typeof (data as { succeeded?: unknown }).succeeded === "boolean" &&
    "ErrorCode" in data &&
    "ErrorMsg" in data
  ) {
    return ("Data" in data ? (data as ApiEnvelope<T>).Data : data) as T;
  }
  return data as T;
}

class ResponseParseError extends Error {
  override readonly name = "ResponseParseError";
}

async function parseResponseBody(response: Response): Promise<unknown> {
  if (response.status === 204 || response.status === 205) return null;
  const text = await response.text();
  const contentType = response.headers.get("content-type") ?? "";
  if (!contentType.includes("application/json")) return text;
  // 空体（如 200 + 空 JSON）按无数据处理；损坏 JSON 必须显式失败，
  // 不能当作 null 成功返回，否则调用方会用空数据覆盖已有列表/统计。
  if (text === "") return null;
  try {
    return JSON.parse(text) as unknown;
  } catch (error) {
    throw new ResponseParseError("无法解析服务端 JSON 响应", { cause: error });
  }
}

/**
 * 统一 HTTP 客户端。
 *
 * - 保留旧 `request(url, options)` 的调用形态与信封解包规则；
 * - 失败时抛出 {@link HttpError}，错误信息与旧实现一致；
 * - 401 时触发全局处理器，支持会话过期统一跳转；
 * - `signal` 可用于页面切换或组件卸载时取消请求，取消错误按原样抛出。
 */
export async function request<T = unknown>(path: string, options: RequestOptions = {}): Promise<T> {
  const url = resolveApiUrl(path, options.query);
  let response: Response;
  try {
    response = await fetch(url, normalizeOptions(options));
  } catch (error) {
    if (isAbortError(error)) throw error;
    throw new HttpError("网络请求失败，请检查网络连接", {
      status: 0,
      code: "NETWORK_ERROR",
      url,
      payload: error,
    });
  }

  if (response.status === 401) {
    unauthorizedHandler?.();
  }

  let data: unknown = null;
  let parseError: unknown = null;
  try {
    data = await parseResponseBody(response);
  } catch (error) {
    if (isAbortError(error)) throw error;
    parseError = error;
  }

  if (!response.ok) {
    // 错误响应体损坏时保留 HTTP 状态，用状态文案作为消息。
    const message = parseError
      ? response.statusText || `请求失败（HTTP ${response.status}）`
      : extractMessage(data, response);
    throw new HttpError(message, {
      status: response.status,
      code: parseError ? String(response.status) : extractCode(data, response.status),
      url,
      payload: parseError ?? data,
    });
  }

  if (parseError) {
    // 200 但响应损坏：必须拒绝，避免把空数据当作成功结果回填。
    throw new HttpError("服务端响应格式异常：无法解析响应内容", {
      status: response.status,
      code: "INVALID_RESPONSE",
      url,
      payload: parseError,
    });
  }

  return unwrapEnvelope<T>(data);
}

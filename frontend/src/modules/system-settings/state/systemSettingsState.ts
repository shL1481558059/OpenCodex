// 服务配置与代理策略的纯业务逻辑：草稿归一化、请求载荷构造与脏检查。
// 不依赖 Vue / Element Plus，可用 node:test / Vitest 直接单测。

import type { ProxySettingsResponse, ProxySettingsUpdatePayload, SystemSettings } from "../api/systemSettings";

export const DEFAULT_USD_CNY_RATE = 7.25;
export const DEFAULT_PORT = 18080;
export const DEFAULT_ACCESS_MODE = "localhost";

export interface ServiceDraft {
  access_mode: string;
  port: number;
}

export interface ProxyDraft {
  intercept_probe_requests: boolean;
  usd_cny_rate: number;
}

/** 服务配置草稿：从服务端响应回填；缺字段时回落到既有默认值。 */
export function toServiceDraft(settings: Partial<SystemSettings> | null | undefined): ServiceDraft {
  return {
    access_mode: settings?.access_mode || DEFAULT_ACCESS_MODE,
    port: Number(settings?.port || DEFAULT_PORT),
  };
}

/** 保存请求只提交访问范围与端口，与既有行为一致。 */
export function buildServiceUpdatePayload(draft: ServiceDraft): {
  access_mode: string;
  port: number;
} {
  return {
    access_mode: draft.access_mode,
    port: Number(draft.port),
  };
}

/** 监听地址文案：0.0.0.0 视为局域网访问。 */
export function bindHostLabel(bindHost: string | undefined | null): string {
  const value = bindHost || "127.0.0.1";
  return value === "0.0.0.0" ? "0.0.0.0（局域网访问）" : "127.0.0.1（仅本地访问）";
}

/**
 * 代理设置响应 -> 草稿。
 *
 * 后端把全部代理设置以字符串存储：`intercept_probe_requests === "true"`，
 * 汇率非法或缺失时回落到 7.25（与既有实现一致）。
 */
export function toProxyDraft(response: ProxySettingsResponse | null | undefined): ProxyDraft {
  const map = response?.settings ?? {};
  const rate = Number(map.usd_cny_rate);
  return {
    intercept_probe_requests: map.intercept_probe_requests === "true",
    usd_cny_rate: Number.isFinite(rate) && rate > 0 ? rate : DEFAULT_USD_CNY_RATE,
  };
}

/** 保存某一个代理设置键：值统一转成字符串，与后端存储格式一致。 */
export function buildProxyUpdatePayload(
  key: "intercept_probe_requests" | "usd_cny_rate",
  draft: ProxyDraft,
): ProxySettingsUpdatePayload {
  if (key === "intercept_probe_requests") {
    return { key, value: String(draft.intercept_probe_requests === true) };
  }
  return { key, value: String(Number(draft.usd_cny_rate || DEFAULT_USD_CNY_RATE)) };
}

/** 草稿是否与已提交的服务端数据不同（决定是否允许/需要保存）。 */
export function isServiceDraftDirty(
  settings: Partial<SystemSettings> | null | undefined,
  draft: ServiceDraft,
): boolean {
  if (!settings) return false;
  const committed = toServiceDraft(settings);
  return committed.access_mode !== draft.access_mode || committed.port !== Number(draft.port);
}

/** 草稿是否与已提交的代理数据不同。 */
export function isProxyDraftDirty(
  response: ProxySettingsResponse | null | undefined,
  draft: ProxyDraft,
): boolean {
  if (!response) return false;
  const committed = toProxyDraft(response);
  return (
    committed.intercept_probe_requests !== draft.intercept_probe_requests ||
    committed.usd_cny_rate !== Number(draft.usd_cny_rate)
  );
}

/** `/users/options` 原始行 -> Element Plus 下拉选项。 */
export function toOwnerOptions(rows: unknown): Array<{ value: string; label: string }> {
  if (!Array.isArray(rows)) return [];
  return rows.map((item) => {
    const row = (item ?? {}) as { id?: unknown; name?: unknown };
    const value = row.id === undefined || row.id === null ? "" : String(row.id);
    const label = typeof row.name === "string" && row.name.length > 0 ? row.name : value;
    return { value, label };
  });
}

/** 重启后跳转的目标地址：优先后端返回，其次已提交配置，最后回退到 /admin/。 */
export function restartRedirectUrl(
  resultAdminUrl: string | undefined | null,
  settingsAdminUrl: string | undefined | null,
): string {
  return resultAdminUrl || settingsAdminUrl || "/admin/";
}

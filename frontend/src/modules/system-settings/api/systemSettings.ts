import { request } from "@/shared/http/client";

/** `GET /system-settings` 响应。 */
export interface SystemSettings {
  access_mode: string;
  bind_host: string;
  port: number;
  managed_by_desktop: boolean;
  restart_required: boolean;
  admin_url: string;
}

export interface SystemSettingsUpdatePayload {
  access_mode: string;
  port: number;
}

/** `/system-settings/proxy-settings` 的键值集合（后端全部以字符串存储）。 */
export interface ProxySettingsResponse {
  settings: Record<string, string>;
}

export interface ProxySettingsUpdatePayload {
  key: string;
  value: string;
}

export function getSystemSettings(signal?: AbortSignal): Promise<SystemSettings> {
  return request<SystemSettings>("/system-settings", { signal });
}

export function updateSystemSettings(
  payload: SystemSettingsUpdatePayload,
  signal?: AbortSignal,
): Promise<SystemSettings> {
  return request<SystemSettings>("/system-settings", { method: "PUT", body: payload, signal });
}

export function getProxySettings(signal?: AbortSignal): Promise<ProxySettingsResponse> {
  return request<ProxySettingsResponse>("/system-settings/proxy-settings", { signal });
}

export function updateProxySettings(
  payload: ProxySettingsUpdatePayload,
  signal?: AbortSignal,
): Promise<ProxySettingsResponse> {
  return request<ProxySettingsResponse>("/system-settings/proxy-settings", {
    method: "PUT",
    body: payload,
    signal,
  });
}

import { request } from "@/shared/http/client";

/** 后端 `/api-keys` 返回的访问密钥条目（列表里不含明文 key）。 */
export interface AccessApiKey {
  id: string;
  owner_username: string;
  name: string;
  key_prefix: string;
  key_suffix: string;
  masked_key: string;
  enabled: boolean;
  created_at: number;
  updated_at: number;
  last_used_at: number | null;
  key: string | null;
}

export interface ApiKeyListResponse {
  keys: AccessApiKey[];
}

/** 创建/更新接口返回单个密钥载荷：`{ key: AccessApiKey }`。 */
export interface ApiKeyPayload {
  key: AccessApiKey;
}

export interface ApiKeyCreatePayload {
  name: string;
  owner_username?: string;
}

export interface ApiKeyUpdatePayload {
  enabled: boolean;
}

export interface ApiKeyImportItem {
  owner_username?: string;
  name: string;
  key: string;
  enabled: boolean;
}

export interface ApiKeyImportPayload {
  keys: ApiKeyImportItem[];
}

/** 归属用户下拉所需的最小用户信息（超级管理员可见）。 */
export interface OwnerUserRow {
  username: string;
  role: string;
  enabled: boolean;
}

export interface OwnerUserListResponse {
  users: OwnerUserRow[];
}

export interface ApiKeyListOptions {
  ownerUsername?: string;
  signal?: AbortSignal;
}

export function listApiKeys(options: ApiKeyListOptions = {}): Promise<ApiKeyListResponse> {
  return request<ApiKeyListResponse>("/api-keys", {
    query: { owner_username: options.ownerUsername },
    signal: options.signal,
  });
}

export function getApiKey(id: string, signal?: AbortSignal): Promise<ApiKeyPayload> {
  return request<ApiKeyPayload>(`/api-keys/${id}`, { signal });
}

export function createApiKey(payload: ApiKeyCreatePayload, signal?: AbortSignal): Promise<ApiKeyPayload> {
  return request<ApiKeyPayload>("/api-keys", { method: "POST", body: payload, signal });
}

export function updateApiKey(
  id: string,
  payload: ApiKeyUpdatePayload,
  signal?: AbortSignal,
): Promise<ApiKeyPayload> {
  return request<ApiKeyPayload>(`/api-keys/${id}`, { method: "PATCH", body: payload, signal });
}

export function deleteApiKey(id: string, signal?: AbortSignal): Promise<{ deleted: boolean }> {
  return request<{ deleted: boolean }>(`/api-keys/${id}`, { method: "DELETE", signal });
}

export function importApiKeys(payload: ApiKeyImportPayload, signal?: AbortSignal): Promise<ApiKeyListResponse> {
  return request<ApiKeyListResponse>("/api-keys/import", { method: "POST", body: payload, signal });
}

/**
 * 新增 Key 弹窗里的「归属用户」下拉。
 *
 * 该端点属于 users 域，但按 ARCHITECTURE「模块之间默认不互相 import」的约定，
 * 页面所需的只读下拉放在本模块 api 内，避免 access-keys -> users 的直接依赖。
 */
export function listOwnerUsers(signal?: AbortSignal): Promise<OwnerUserListResponse> {
  return request<OwnerUserListResponse>("/users", { signal });
}

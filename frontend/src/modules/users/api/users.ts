import { request } from "@/shared/http/client";

/** 用户列表条目（后端 `/users` 响应）。 */
export interface UserRow {
  username: string;
  role: string;
  enabled: boolean;
  created_at: number;
  updated_at: number;
}

export interface UserListResponse {
  users: UserRow[];
}

export interface UserPayload {
  user: UserRow;
}

export interface UserCreatePayload {
  username: string;
  password: string;
  enabled: boolean;
}

export interface UserUpdatePayload {
  enabled?: boolean;
  password?: string;
}

export interface DeleteUserResponse {
  deleted: boolean;
  user: UserRow;
}

/** 下拉选项（`/users/options`），id 为字符串类型的用户标识。 */
export interface SelectOption {
  id: string | number;
  name: string | null;
}

export function listUsers(signal?: AbortSignal): Promise<UserListResponse> {
  return request<UserListResponse>("/users", { signal });
}

export function listUserOptions(signal?: AbortSignal): Promise<SelectOption[]> {
  return request<SelectOption[]>("/users/options", { signal });
}

export function createUser(payload: UserCreatePayload, signal?: AbortSignal): Promise<UserPayload> {
  return request<UserPayload>("/users", { method: "POST", body: payload, signal });
}

export function updateUser(
  username: string,
  payload: UserUpdatePayload,
  signal?: AbortSignal,
): Promise<UserPayload> {
  return request<UserPayload>(`/users/${encodeURIComponent(username)}`, {
    method: "PATCH",
    body: payload,
    signal,
  });
}

export function deleteUser(username: string, signal?: AbortSignal): Promise<DeleteUserResponse> {
  return request<DeleteUserResponse>(`/users/${encodeURIComponent(username)}`, {
    method: "DELETE",
    signal,
  });
}

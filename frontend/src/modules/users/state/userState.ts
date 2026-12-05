// 用户管理页面的纯业务逻辑：保护规则与请求载荷构造。
// 不依赖 Vue / Element Plus，可直接用 Vitest 单测。

import type { UserCreatePayload, UserRow, UserUpdatePayload } from "../api/users";

export interface UserCreateDraft {
  username: string;
  password: string;
  enabled: boolean;
}

export interface ResetPasswordDraft {
  username: string;
  password: string;
}

/**
 * 超级管理员账号不允许被停用：避免把自己锁在系统外。
 * 与既有页面行为一致（停用按钮禁用）。
 */
export function isProtectedSuperadmin(row: Pick<UserRow, "role">): boolean {
  return row.role === "superadmin";
}

/** 当前登录用户不允许删除自己的账号。 */
export function isCurrentUser(
  row: Pick<UserRow, "username">,
  currentUsername: string | null | undefined,
): boolean {
  if (!currentUsername) return false;
  return currentUsername === row.username;
}

export function buildCreateUserPayload(draft: UserCreateDraft): UserCreatePayload {
  return {
    username: draft.username,
    password: draft.password,
    enabled: draft.enabled === true,
  };
}

/** 启停请求：传入目标状态，避免把 UI 表达式散落在页面里。 */
export function buildToggleUserPayload(nextEnabled: boolean): UserUpdatePayload {
  return { enabled: nextEnabled };
}

export function buildResetPasswordPayload(password: string): UserUpdatePayload {
  return { password };
}

/** 统计卡片：总数、启用数、超级管理员数。 */
export function summarizeUsers(users: UserRow[]): {
  total: number;
  enabledCount: number;
  superadminCount: number;
} {
  return {
    total: users.length,
    enabledCount: users.filter((user) => user.enabled !== false).length,
    superadminCount: users.filter((user) => user.role === "superadmin").length,
  };
}

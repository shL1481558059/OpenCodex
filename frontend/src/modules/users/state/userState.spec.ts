import { describe, expect, it } from "vitest";
import type { UserRow } from "../api/users";
import {
  buildCreateUserPayload,
  buildResetPasswordPayload,
  buildToggleUserPayload,
  isCurrentUser,
  isProtectedSuperadmin,
  summarizeUsers,
} from "./userState";

function user(overrides: Partial<UserRow> = {}): UserRow {
  return {
    username: "alice",
    role: "user",
    enabled: true,
    created_at: 1774000000,
    updated_at: 1774000000,
    ...overrides,
  };
}

describe("保护规则", () => {
  it("超级管理员受保护，普通用户不受保护", () => {
    expect(isProtectedSuperadmin({ role: "superadmin" })).toBe(true);
    expect(isProtectedSuperadmin({ role: "user" })).toBe(false);
  });

  it("只有用户名完全一致时才是当前用户", () => {
    expect(isCurrentUser({ username: "alice" }, "alice")).toBe(true);
    expect(isCurrentUser({ username: "alice" }, "bob")).toBe(false);
    expect(isCurrentUser({ username: "alice" }, "")).toBe(false);
    expect(isCurrentUser({ username: "alice" }, null)).toBe(false);
  });
});

describe("请求载荷构造", () => {
  it("创建用户提交草稿三字段", () => {
    expect(buildCreateUserPayload({ username: "bob", password: "pw", enabled: false })).toEqual({
      username: "bob",
      password: "pw",
      enabled: false,
    });
    expect(buildCreateUserPayload({ username: "bob", password: "pw", enabled: true }).enabled).toBe(true);
  });

  it("启停与重置密码只提交对应字段", () => {
    expect(buildToggleUserPayload(true)).toEqual({ enabled: true });
    expect(buildToggleUserPayload(false)).toEqual({ enabled: false });
    expect(buildResetPasswordPayload("new-pw")).toEqual({ password: "new-pw" });
  });
});

describe("summarizeUsers", () => {
  it("统计总数、启用数与超管数", () => {
    expect(
      summarizeUsers([
        user(),
        user({ username: "admin", role: "superadmin" }),
        user({ username: "carol", enabled: false }),
      ]),
    ).toEqual({ total: 3, enabledCount: 2, superadminCount: 1 });
  });
});

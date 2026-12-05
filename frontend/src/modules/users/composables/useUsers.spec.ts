import { describe, expect, it, vi, beforeEach } from "vitest";
import { defineComponent } from "vue";
import { mount } from "@vue/test-utils";
import type { UserRow } from "../api/users";

const listUsers = vi.fn();
const createUser = vi.fn();
const updateUser = vi.fn();
const deleteUser = vi.fn();
const messageError = vi.fn();
const messageSuccess = vi.fn();

vi.mock("../api/users", () => ({
  listUsers: (...args: unknown[]) => listUsers(...args),
  createUser: (...args: unknown[]) => createUser(...args),
  updateUser: (...args: unknown[]) => updateUser(...args),
  deleteUser: (...args: unknown[]) => deleteUser(...args),
}));

vi.mock("element-plus/es/components/message/index.mjs", () => ({
  ElMessage: {
    error: (...args: unknown[]) => messageError(...args),
    success: (...args: unknown[]) => messageSuccess(...args),
  },
}));

import { useUsers } from "./useUsers";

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

function mountComposable(currentUsername = "admin") {
  let api!: ReturnType<typeof useUsers>;
  const wrapper = mount(
    defineComponent({
      setup() {
        api = useUsers({ currentUsername: () => currentUsername });
        return () => null;
      },
    }),
  );
  return { api, wrapper };
}

describe("useUsers", () => {
  beforeEach(() => {
    listUsers.mockReset().mockResolvedValue({ users: [user()] });
    createUser.mockReset();
    updateUser.mockReset();
    deleteUser.mockReset();
    messageError.mockReset();
    messageSuccess.mockReset();
  });

  it("加载用户列表", async () => {
    const { api, wrapper } = mountComposable();
    await api.loadUsers();

    expect(api.users.value).toEqual([user()]);
    wrapper.unmount();
  });

  it("创建成功后刷新列表并提示；失败时保留草稿与弹窗状态", async () => {
    const { api, wrapper } = mountComposable();
    createUser.mockResolvedValue({ user: user({ username: "bob" }) });
    api.createDraft.username = "bob";
    api.createDraft.password = "pw";

    expect(await api.createNewUser()).toBe(true);
    expect(createUser).toHaveBeenCalledWith({ username: "bob", password: "pw", enabled: true });
    expect(listUsers).toHaveBeenCalledTimes(1);
    expect(messageSuccess).toHaveBeenCalledWith("用户 bob 创建成功");

    createUser.mockRejectedValue(new Error("创建失败"));
    expect(await api.createNewUser()).toBe(false);
    expect(api.createDraft).toEqual({ username: "bob", password: "pw", enabled: true });
    expect(messageError).toHaveBeenCalledWith("创建失败");
    wrapper.unmount();
  });

  it("启停与删除走对应接口后刷新", async () => {
    const { api, wrapper } = mountComposable();
    updateUser.mockResolvedValue({ user: user({ enabled: false }) });
    deleteUser.mockResolvedValue({ deleted: true, user: user() });

    await api.toggleUser(user());
    expect(updateUser).toHaveBeenCalledWith("alice", { enabled: false });

    await api.removeUser(user());
    expect(deleteUser).toHaveBeenCalledWith("alice");
    expect(listUsers).toHaveBeenCalledTimes(2);
    wrapper.unmount();
  });

  it("重置密码成功后提示；失败时保留草稿", async () => {
    const { api, wrapper } = mountComposable();
    updateUser.mockResolvedValue({ user: user() });
    api.openResetPassword(user());
    api.resetDraft.password = "new-pw";

    expect(await api.submitResetPassword()).toBe(true);
    expect(updateUser).toHaveBeenCalledWith("alice", { password: "new-pw" });
    expect(messageSuccess).toHaveBeenCalledWith("密码已重置");

    updateUser.mockRejectedValue(new Error("重置失败"));
    api.resetDraft.password = "another";
    expect(await api.submitResetPassword()).toBe(false);
    expect(messageError).toHaveBeenCalledWith("重置失败");
    wrapper.unmount();
  });

  it("新建用户草稿脏状态只在输入后为真", () => {
    const { api, wrapper } = mountComposable();

    expect(api.createDraftDirty.value).toBe(false);

    api.createDraft.username = "bob";
    expect(api.createDraftDirty.value).toBe(true);

    api.resetCreateDraft();
    expect(api.createDraftDirty.value).toBe(false);

    api.createDraft.password = "pw";
    expect(api.createDraftDirty.value).toBe(true);

    api.resetCreateDraft();
    api.createDraft.username = "   ";
    expect(api.createDraftDirty.value).toBe(false);
    wrapper.unmount();
  });

  it("重置密码草稿脏状态随密码输入变化，关闭后可清理", () => {
    const { api, wrapper } = mountComposable();

    api.openResetPassword(user());
    expect(api.resetDraftDirty.value).toBe(false);

    api.resetDraft.password = "new-pw";
    expect(api.resetDraftDirty.value).toBe(true);

    api.clearResetPasswordDraft();
    expect(api.resetDraftDirty.value).toBe(false);
    wrapper.unmount();
  });

  it("保护规则从 session 当前用户派生", () => {
    const { api, wrapper } = mountComposable("alice");

    expect(api.isRowProtected(user({ role: "superadmin" }))).toBe(true);
    expect(api.isRowCurrentUser(user({ username: "alice" }))).toBe(true);
    expect(api.isRowCurrentUser(user({ username: "bob" }))).toBe(false);
    wrapper.unmount();
  });
});

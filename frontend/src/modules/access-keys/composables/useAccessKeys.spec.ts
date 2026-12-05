import { describe, expect, it, vi, beforeEach } from "vitest";
import { defineComponent } from "vue";
import { mount } from "@vue/test-utils";
import type { AccessApiKey } from "../api/apiKeys";

const listApiKeys = vi.fn();
const listOwnerUsers = vi.fn();
const createApiKey = vi.fn();
const updateApiKey = vi.fn();
const deleteApiKey = vi.fn();
const importApiKeys = vi.fn();
const messageError = vi.fn();
const messageSuccess = vi.fn();
const downloadJson = vi.fn();

vi.mock("../api/apiKeys", () => ({
  listApiKeys: (...args: unknown[]) => listApiKeys(...args),
  listOwnerUsers: (...args: unknown[]) => listOwnerUsers(...args),
  createApiKey: (...args: unknown[]) => createApiKey(...args),
  updateApiKey: (...args: unknown[]) => updateApiKey(...args),
  deleteApiKey: (...args: unknown[]) => deleteApiKey(...args),
  importApiKeys: (...args: unknown[]) => importApiKeys(...args),
}));

vi.mock("@/shared/utils/download", () => ({
  downloadJson: (...args: unknown[]) => downloadJson(...args),
}));

vi.mock("element-plus/es/components/message/index.mjs", () => ({
  ElMessage: {
    error: (...args: unknown[]) => messageError(...args),
    success: (...args: unknown[]) => messageSuccess(...args),
  },
}));

import { useAccessKeys } from "./useAccessKeys";

const KEY: AccessApiKey = {
  id: "k1",
  owner_username: "alice",
  name: "本机 Codex",
  key_prefix: "sk-abc",
  key_suffix: "xyz",
  masked_key: "sk-abc***xyz",
  enabled: true,
  created_at: 1774000000,
  updated_at: 1774000100,
  last_used_at: 1774000200,
  key: null,
};

function mountComposable(isSuperadmin = false) {
  let api!: ReturnType<typeof useAccessKeys>;
  const wrapper = mount(
    defineComponent({
      setup() {
        api = useAccessKeys(() => isSuperadmin);
        return () => null;
      },
    }),
  );
  return { api, wrapper };
}

describe("useAccessKeys", () => {
  beforeEach(() => {
    listApiKeys.mockReset().mockResolvedValue({ keys: [KEY] });
    listOwnerUsers.mockReset().mockResolvedValue({ users: [] });
    createApiKey.mockReset();
    updateApiKey.mockReset();
    deleteApiKey.mockReset();
    importApiKeys.mockReset();
    messageError.mockReset();
    messageSuccess.mockReset();
    downloadJson.mockReset();
  });

  it("加载列表并计算统计", async () => {
    const { api, wrapper } = mountComposable();
    await api.loadAccessKeys();

    expect(api.keys.value).toEqual([KEY]);
    expect(api.summary.value).toEqual({ total: 1, enabledCount: 1, lastUsedAt: 1774000200 });
    wrapper.unmount();
  });

  it("导入非法文件时不发请求且提示格式错误", async () => {
    const { api, wrapper } = mountComposable();

    const ok = await api.importFromText(JSON.stringify({ foo: 1 }));

    expect(ok).toBe(false);
    expect(importApiKeys).not.toHaveBeenCalled();
    expect(messageError).toHaveBeenCalledWith("导入文件格式不正确：缺少 keys 数组");
    wrapper.unmount();
  });

  it("导入合法文件后提交归一化条目并刷新列表", async () => {
    const { api, wrapper } = mountComposable();
    importApiKeys.mockResolvedValue({ keys: [KEY] });

    const ok = await api.importFromText(JSON.stringify({ keys: [{ name: "k", key: "sk-1" }] }));

    expect(ok).toBe(true);
    expect(importApiKeys).toHaveBeenCalledWith({
      keys: [{ owner_username: undefined, name: "k", key: "sk-1", enabled: true }],
    });
    expect(listApiKeys).toHaveBeenCalledTimes(1);
    expect(messageSuccess).toHaveBeenCalledWith("API Key 导入成功");
    wrapper.unmount();
  });

  it("导入请求失败时不显示成功提示", async () => {
    const { api, wrapper } = mountComposable();
    importApiKeys.mockRejectedValue(new Error("导入失败"));

    const ok = await api.importFromText(JSON.stringify({ keys: [{ name: "k", key: "sk-1" }] }));

    expect(ok).toBe(false);
    expect(messageError).toHaveBeenCalledWith("导入失败");
    expect(messageSuccess).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("普通用户创建 Key 不提交 owner_username", async () => {
    const { api, wrapper } = mountComposable(false);
    createApiKey.mockResolvedValue({ key: { ...KEY, key: "sk-plain" } });
    api.draft.owner_username = "bob";
    api.draft.name = "新 Key";

    const created = await api.createKey();

    expect(createApiKey).toHaveBeenCalledWith({ name: "新 Key" });
    expect(created?.key).toBe("sk-plain");
    expect(api.createdKey.value?.key).toBe("sk-plain");
    wrapper.unmount();
  });

  it("超管创建 Key 提交归属用户，失败时保留草稿", async () => {
    const { api, wrapper } = mountComposable(true);
    createApiKey.mockRejectedValue(new Error("创建失败"));
    api.draft.owner_username = "bob";
    api.draft.name = "新 Key";

    const created = await api.createKey();

    expect(createApiKey).toHaveBeenCalledWith({ name: "新 Key", owner_username: "bob" });
    expect(created).toBeNull();
    expect(api.draft).toEqual({ owner_username: "bob", name: "新 Key" });
    expect(messageError).toHaveBeenCalledWith("创建失败");
    wrapper.unmount();
  });

  it("启停与删除走对应接口后刷新列表", async () => {
    const { api, wrapper } = mountComposable();
    updateApiKey.mockResolvedValue({ key: KEY });
    deleteApiKey.mockResolvedValue({ deleted: true });

    await api.toggleKey(KEY);
    expect(updateApiKey).toHaveBeenCalledWith("k1", { enabled: false });

    await api.removeKey(KEY);
    expect(deleteApiKey).toHaveBeenCalledWith("k1");
    expect(listApiKeys).toHaveBeenCalledTimes(2);
    wrapper.unmount();
  });

  it("新建 Key 弹窗脏状态基于打开时快照", () => {
    const { api, wrapper } = mountComposable();

    expect(api.draftDirty.value).toBe(false);

    api.openDialog();
    expect(api.draftDirty.value).toBe(false);

    api.draft.name = "本机 Codex";
    expect(api.draftDirty.value).toBe(true);

    api.draft.name = "";
    expect(api.draftDirty.value).toBe(false);
    wrapper.unmount();
  });

  it("创建成功后重置脏状态，关闭弹窗清理快照", async () => {
    const { api, wrapper } = mountComposable();
    createApiKey.mockResolvedValue({ key: { ...KEY, key: "sk-plain" } });

    api.openDialog();
    api.draft.name = "新 Key";
    expect(api.draftDirty.value).toBe(true);

    await api.createKey();
    expect(api.draftDirty.value).toBe(false);

    // 创建成功后再改草稿仍算脏（尚未再次保存）。
    api.draft.name = "再改一次";
    expect(api.draftDirty.value).toBe(true);

    api.clearDraftSnapshot();
    expect(api.draftDirty.value).toBe(false);
    wrapper.unmount();
  });

  it("编辑归属用户或名称相对快照不同即算脏", () => {
    const { api, wrapper } = mountComposable(true);

    api.openDialog();
    api.draft.owner_username = "alice";
    expect(api.draftDirty.value).toBe(true);
    wrapper.unmount();
  });

  it("导出使用统一下载工具与既有文件结构", async () => {
    const { api, wrapper } = mountComposable();
    await api.loadAccessKeys();

    api.exportKeys();

    expect(downloadJson).toHaveBeenCalledTimes(1);
    const [filename, payload] = downloadJson.mock.calls[0];
    expect(String(filename)).toMatch(/^api-keys-\d+\.json$/);
    expect(payload).toMatchObject({ type: "api_keys" });
    expect(messageSuccess).toHaveBeenCalledWith("API Key 已导出（含明文，请妥善保管）");
    wrapper.unmount();
  });
});

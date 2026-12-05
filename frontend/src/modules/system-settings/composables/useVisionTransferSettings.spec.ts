import { describe, expect, it, vi, beforeEach } from "vitest";
import { defineComponent } from "vue";
import { mount } from "@vue/test-utils";
import type { VisionTransferSettings } from "../api/visionTransfer";

const getVisionTransferSettings = vi.fn();
const listVisionTransferCandidates = vi.fn();
const saveVisionTransferSettings = vi.fn();
const deleteVisionTransferSettings = vi.fn();
const listOwnerOptions = vi.fn();
const messageError = vi.fn();
const messageSuccess = vi.fn();

vi.mock("../api/visionTransfer", () => ({
  getVisionTransferSettings: (...args: unknown[]) => getVisionTransferSettings(...args),
  listVisionTransferCandidates: (...args: unknown[]) => listVisionTransferCandidates(...args),
  saveVisionTransferSettings: (...args: unknown[]) => saveVisionTransferSettings(...args),
  deleteVisionTransferSettings: (...args: unknown[]) => deleteVisionTransferSettings(...args),
}));

vi.mock("../api/serviceSettings", () => ({
  listOwnerOptions: (...args: unknown[]) => listOwnerOptions(...args),
}));

vi.mock("element-plus/es/components/message/index.mjs", () => ({
  ElMessage: {
    error: (...args: unknown[]) => messageError(...args),
    success: (...args: unknown[]) => messageSuccess(...args),
  },
}));

import { useVisionTransferSettings } from "./useVisionTransferSettings";

const CANDIDATES = [
  { channel_id: "c1", channel_name: "视觉渠道", channel_type: "chat", model: "vision-a", upstream_model: "up-a" },
  { channel_id: "c2", channel_name: "备用渠道", channel_type: "responses", model: "vision-b", upstream_model: "up-b" },
];

const SETTINGS: VisionTransferSettings = {
  owner_username: "alice",
  configured: true,
  primary: {
    channel_id: "c1",
    channel_name: "视觉渠道",
    channel_type: "chat",
    model: "vision-a",
    upstream_model: "up-a",
    available: true,
    reason: "",
  },
  fallback: null,
  updated_at: 1774000000,
};

/** state 来自共享的 JS 模块，其 server 字段在声明期是 null，读取时按服务端形状收窄。 */
function readPrimaryModel(api: ReturnType<typeof useVisionTransferSettings>): string | undefined {
  const primary = (api.state.server as { primary: { model: string } | null }).primary;
  return primary?.model;
}

function mountComposable(isSuperadmin = true) {
  let api!: ReturnType<typeof useVisionTransferSettings>;
  const wrapper = mount(
    defineComponent({
      setup() {
        api = useVisionTransferSettings(() => isSuperadmin);
        return () => null;
      },
    }),
  );
  return { api, wrapper };
}

describe("useVisionTransferSettings", () => {
  beforeEach(() => {
    getVisionTransferSettings.mockReset().mockResolvedValue(SETTINGS);
    listVisionTransferCandidates.mockReset().mockResolvedValue({ owner_username: "alice", candidates: CANDIDATES });
    saveVisionTransferSettings.mockReset();
    deleteVisionTransferSettings.mockReset();
    listOwnerOptions.mockReset().mockResolvedValue([{ id: "alice", name: "alice" }]);
    messageError.mockReset();
    messageSuccess.mockReset();
  });

  it("加载候选与已保存配置并回填草稿", async () => {
    const { api, wrapper } = mountComposable();
    await api.load();

    expect(getVisionTransferSettings).toHaveBeenCalledWith(undefined, expect.anything());
    expect(api.hasCandidates.value).toBe(true);
    expect(api.draft.primary).toEqual({ channelId: "c1", model: "vision-a" });
    expect(api.owner.value).toBe("alice");
    wrapper.unmount();
  });

  it("切换归属用户时按 owner 查询并可用代次守卫丢弃旧响应", async () => {
    let resolveFirst!: (value: VisionTransferSettings) => void;
    const first = new Promise<VisionTransferSettings>((resolve) => {
      resolveFirst = resolve;
    });
    getVisionTransferSettings.mockReturnValueOnce(first).mockResolvedValueOnce({
      ...SETTINGS,
      owner_username: "bob",
      primary: { ...SETTINGS.primary!, channel_id: "c2", model: "vision-b" },
    });
    listVisionTransferCandidates.mockResolvedValue({ owner_username: "bob", candidates: CANDIDATES });

    const { api, wrapper } = mountComposable();
    api.owner.value = "alice";
    const firstLoad = api.load();

    api.owner.value = "bob";
    const secondLoad = api.load();
    await secondLoad;

    // 旧响应当到达时不能覆盖新 owner 的草稿。
    resolveFirst({ ...SETTINGS, primary: { ...SETTINGS.primary!, model: "stale-model" } });
    await firstLoad;

    expect(api.draft.primary.model).toBe("vision-b");
    expect(api.owner.value).toBe("bob");
    wrapper.unmount();
  });

  it("保存失败时草稿与已提交状态都不变", async () => {
    const { api, wrapper } = mountComposable();
    await api.load();
    api.draft.primary.model = "vision-b";
    saveVisionTransferSettings.mockRejectedValue(new Error("保存失败"));

    await api.save();

    expect(api.draft.primary).toEqual({ channelId: "c1", model: "vision-b" });
    expect(readPrimaryModel(api)).toBe("vision-a");
    expect(api.state.configured).toBe(true);
    expect(messageError).toHaveBeenCalledWith("保存失败");
    expect(messageSuccess).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("保存成功后才用服务端返回回填", async () => {
    const { api, wrapper } = mountComposable();
    await api.load();
    api.draft.primary = { channelId: "c2", model: "vision-b" };
    saveVisionTransferSettings.mockResolvedValue({
      ...SETTINGS,
      primary: { ...SETTINGS.primary!, channel_id: "c2", model: "vision-b" },
    });

    await api.save();

    expect(saveVisionTransferSettings).toHaveBeenCalledWith({
      owner_username: "alice",
      primary: { channel_id: "c2", model: "vision-b" },
      fallback: null,
    });
    expect(readPrimaryModel(api)).toBe("vision-b");
    expect(messageSuccess).toHaveBeenCalledWith("配置已保存，立即生效");
    wrapper.unmount();
  });

  it("dirty：初始不脏，修改后变脏，加载/保存成功回填后复位", async () => {
    const { api, wrapper } = mountComposable();

    // 加载前 server 为空、draft 为空，不能误判为脏。
    expect(api.dirty.value).toBe(false);

    await api.load();
    expect(api.dirty.value).toBe(false);

    api.draft.primary.model = "vision-b";
    expect(api.dirty.value).toBe(true);

    saveVisionTransferSettings.mockResolvedValue({
      ...SETTINGS,
      primary: { ...SETTINGS.primary!, model: "vision-b" },
    });
    await api.save();
    expect(api.dirty.value).toBe(false);

    // 兜底组从空变为已填写也算修改。
    api.draft.fallback = { channelId: "c2", model: "vision-b" };
    expect(api.dirty.value).toBe(true);

    // 重新加载丢弃草稿并复位。
    getVisionTransferSettings.mockResolvedValue(SETTINGS);
    await api.load();
    expect(api.dirty.value).toBe(false);
    expect(api.draft.fallback).toEqual({ channelId: "", model: "" });
    wrapper.unmount();
  });

  it("保存失败时脏状态保持", async () => {
    const { api, wrapper } = mountComposable();
    await api.load();
    api.draft.primary.model = "vision-b";
    saveVisionTransferSettings.mockRejectedValue(new Error("保存失败"));

    await api.save();

    expect(api.dirty.value).toBe(true);
    wrapper.unmount();
  });

  it("普通用户不请求全局归属用户下拉", async () => {
    const { api, wrapper } = mountComposable(false);
    await api.loadOwnerOptions();
    expect(listOwnerOptions).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("超管加载归属用户下拉并映射为选项", async () => {
    const { api, wrapper } = mountComposable(true);
    await api.loadOwnerOptions();
    expect(api.ownerOptions.value).toEqual([{ value: "alice", label: "alice" }]);
    wrapper.unmount();
  });
});

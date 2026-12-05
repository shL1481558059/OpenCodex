import { describe, expect, it, vi, beforeEach } from "vitest";
import { defineComponent } from "vue";
import { mount } from "@vue/test-utils";
import type { SystemSettings } from "../api/systemSettings";

const getSystemSettings = vi.fn();
const updateSystemSettings = vi.fn();
const messageError = vi.fn();
const messageSuccess = vi.fn();

vi.mock("../api/systemSettings", () => ({
  getSystemSettings: (...args: unknown[]) => getSystemSettings(...args),
  updateSystemSettings: (...args: unknown[]) => updateSystemSettings(...args),
}));

vi.mock("element-plus/es/components/message/index.mjs", () => ({
  ElMessage: {
    error: (...args: unknown[]) => messageError(...args),
    success: (...args: unknown[]) => messageSuccess(...args),
  },
}));

import { useServiceSettings } from "./useServiceSettings";

const COMMITTED: SystemSettings = {
  access_mode: "localhost",
  bind_host: "127.0.0.1",
  port: 18080,
  managed_by_desktop: false,
  restart_required: false,
  admin_url: "http://127.0.0.1:18080/admin/",
};

function mountSettings() {
  let api!: ReturnType<typeof useServiceSettings>;
  const wrapper = mount(
    defineComponent({
      setup() {
        api = useServiceSettings();
        return () => null;
      },
    }),
  );
  return { api, wrapper };
}

describe("useServiceSettings：保存失败的事务性", () => {
  beforeEach(() => {
    getSystemSettings.mockReset();
    updateSystemSettings.mockReset();
    messageError.mockReset();
    messageSuccess.mockReset();
  });

  it("加载成功回填草稿与已提交数据", async () => {
    getSystemSettings.mockResolvedValue(COMMITTED);
    const { api, wrapper } = mountSettings();

    await api.load();

    expect(api.committed.value).toEqual(COMMITTED);
    expect(api.draft).toEqual({ access_mode: "localhost", port: 18080 });
    expect(api.restartRequired.value).toBe(false);
    wrapper.unmount();
  });

  it("保存失败时保留用户草稿且不改动已提交数据", async () => {
    getSystemSettings.mockResolvedValue(COMMITTED);
    updateSystemSettings.mockRejectedValue(new Error("保存失败"));
    const { api, wrapper } = mountSettings();

    await api.load();
    api.draft.access_mode = "lan";
    api.draft.port = 19000;

    await api.save();

    expect(api.committed.value).toEqual(COMMITTED);
    expect(api.draft).toEqual({ access_mode: "lan", port: 19000 });
    expect(messageError).toHaveBeenCalledWith("保存失败");
    expect(messageSuccess).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("dirty：初始不脏，修改后变脏，加载/保存成功回填后复位", async () => {
    getSystemSettings.mockResolvedValue(COMMITTED);
    const { api, wrapper } = mountSettings();

    // 加载前没有已提交数据，不能误判为脏。
    expect(api.dirty.value).toBe(false);

    await api.load();
    expect(api.dirty.value).toBe(false);

    api.draft.access_mode = "lan";
    expect(api.dirty.value).toBe(true);

    updateSystemSettings.mockResolvedValue({ ...COMMITTED, access_mode: "lan", bind_host: "0.0.0.0" });
    await api.save();
    expect(api.dirty.value).toBe(false);

    // 再次修改后重新加载应丢弃草稿并复位脏状态。
    api.draft.port = 19999;
    expect(api.dirty.value).toBe(true);
    getSystemSettings.mockResolvedValue({ ...COMMITTED, port: 18080 });
    await api.load();
    expect(api.dirty.value).toBe(false);
    wrapper.unmount();
  });

  it("保存失败时脏状态保持", async () => {
    getSystemSettings.mockResolvedValue(COMMITTED);
    updateSystemSettings.mockRejectedValue(new Error("保存失败"));
    const { api, wrapper } = mountSettings();

    await api.load();
    api.draft.access_mode = "lan";

    await api.save();

    expect(api.dirty.value).toBe(true);
    wrapper.unmount();
  });

  it("保存成功才用服务端返回回填，并提示重启", async () => {
    getSystemSettings.mockResolvedValue(COMMITTED);
    const saved: SystemSettings = {
      ...COMMITTED,
      access_mode: "lan",
      bind_host: "0.0.0.0",
      restart_required: true,
    };
    updateSystemSettings.mockResolvedValue(saved);
    const { api, wrapper } = mountSettings();

    await api.load();
    api.draft.access_mode = "lan";
    await api.save();

    expect(updateSystemSettings).toHaveBeenCalledWith({ access_mode: "lan", port: 18080 });
    expect(api.committed.value).toEqual(saved);
    expect(api.draft).toEqual({ access_mode: "lan", port: 18080 });
    expect(api.restartRequired.value).toBe(true);
    expect(messageSuccess).toHaveBeenCalledWith("配置已保存，重启后生效");
    wrapper.unmount();
  });
});

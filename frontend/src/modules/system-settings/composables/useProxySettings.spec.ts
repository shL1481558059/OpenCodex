import { describe, expect, it, vi, beforeEach } from "vitest";
import { defineComponent } from "vue";
import { mount } from "@vue/test-utils";
import type { ProxySettingsResponse } from "../api/systemSettings";

const getProxySettings = vi.fn();
const updateProxySettings = vi.fn();
const messageError = vi.fn();
const messageSuccess = vi.fn();

vi.mock("../api/systemSettings", () => ({
  getProxySettings: (...args: unknown[]) => getProxySettings(...args),
  updateProxySettings: (...args: unknown[]) => updateProxySettings(...args),
}));

vi.mock("element-plus/es/components/message/index.mjs", () => ({
  ElMessage: {
    error: (...args: unknown[]) => messageError(...args),
    success: (...args: unknown[]) => messageSuccess(...args),
  },
}));

import { useProxySettings } from "./useProxySettings";

const COMMITTED: ProxySettingsResponse = {
  settings: { intercept_probe_requests: "false", usd_cny_rate: "7.25" },
};

function mountSettings() {
  let api!: ReturnType<typeof useProxySettings>;
  const wrapper = mount(
    defineComponent({
      setup() {
        api = useProxySettings();
        return () => null;
      },
    }),
  );
  return { api, wrapper };
}

describe("useProxySettings：草稿与已提交数据分离", () => {
  beforeEach(() => {
    getProxySettings.mockReset();
    updateProxySettings.mockReset();
    messageError.mockReset();
    messageSuccess.mockReset();
  });

  it("加载成功回填草稿", async () => {
    getProxySettings.mockResolvedValue(COMMITTED);
    const { api, wrapper } = mountSettings();

    await api.load();

    expect(api.draft).toEqual({ intercept_probe_requests: false, usd_cny_rate: 7.25 });
    wrapper.unmount();
  });

  it("保存失败时草稿保留、已提交数据不变", async () => {
    getProxySettings.mockResolvedValue(COMMITTED);
    updateProxySettings.mockRejectedValue(new Error("保存失败"));
    const { api, wrapper } = mountSettings();

    await api.load();
    api.draft.intercept_probe_requests = true;

    await api.save();

    expect(api.committed.value).toEqual(COMMITTED);
    expect(api.draft.intercept_probe_requests).toBe(true);
    expect(messageError).toHaveBeenCalledWith("保存失败");
    wrapper.unmount();
  });

  it("dirty：初始不脏，修改后变脏，加载/保存成功回填后复位", async () => {
    getProxySettings.mockResolvedValue(COMMITTED);
    const { api, wrapper } = mountSettings();

    expect(api.dirty.value).toBe(false);

    await api.load();
    expect(api.dirty.value).toBe(false);

    api.draft.intercept_probe_requests = true;
    expect(api.dirty.value).toBe(true);

    updateProxySettings.mockResolvedValue({
      settings: { intercept_probe_requests: "true", usd_cny_rate: "7.25" },
    });
    await api.save();
    expect(api.dirty.value).toBe(false);

    api.draft.usd_cny_rate = 7.4;
    expect(api.dirty.value).toBe(true);
    updateProxySettings.mockResolvedValue({
      settings: { intercept_probe_requests: "true", usd_cny_rate: "7.4" },
    });
    await api.saveUsdCnyRate();
    expect(api.dirty.value).toBe(false);

    // 重新加载同样复位脏状态。
    api.draft.usd_cny_rate = 8;
    expect(api.dirty.value).toBe(true);
    getProxySettings.mockResolvedValue({ settings: { intercept_probe_requests: "true", usd_cny_rate: "7.4" } });
    await api.load();
    expect(api.dirty.value).toBe(false);
    wrapper.unmount();
  });

  it("保存失败时脏状态保持", async () => {
    getProxySettings.mockResolvedValue(COMMITTED);
    updateProxySettings.mockRejectedValue(new Error("保存失败"));
    const { api, wrapper } = mountSettings();

    await api.load();
    api.draft.intercept_probe_requests = true;

    await api.save();

    expect(api.dirty.value).toBe(true);
    wrapper.unmount();
  });

  it("保存成功提交字符串值并回填", async () => {
    getProxySettings.mockResolvedValue(COMMITTED);
    const saved: ProxySettingsResponse = {
      settings: { intercept_probe_requests: "true", usd_cny_rate: "7.4" },
    };
    updateProxySettings.mockResolvedValue(saved);
    const { api, wrapper } = mountSettings();

    await api.load();
    api.draft.intercept_probe_requests = true;
    await api.save();
    expect(updateProxySettings).toHaveBeenLastCalledWith({
      key: "intercept_probe_requests",
      value: "true",
    });

    api.draft.usd_cny_rate = 7.4;
    await api.saveUsdCnyRate();
    expect(updateProxySettings).toHaveBeenLastCalledWith({ key: "usd_cny_rate", value: "7.4" });

    expect(api.committed.value).toEqual(saved);
    expect(api.draft).toEqual({ intercept_probe_requests: true, usd_cny_rate: 7.4 });
    wrapper.unmount();
  });
});

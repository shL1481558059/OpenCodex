import { describe, expect, it } from "vitest";
import type { ProxySettingsResponse, SystemSettings } from "../api/systemSettings";
import {
  DEFAULT_PORT,
  DEFAULT_USD_CNY_RATE,
  bindHostLabel,
  buildProxyUpdatePayload,
  buildServiceUpdatePayload,
  isProxyDraftDirty,
  isServiceDraftDirty,
  restartRedirectUrl,
  toOwnerOptions,
  toProxyDraft,
  toServiceDraft,
} from "./systemSettingsState";

const SETTINGS: SystemSettings = {
  access_mode: "lan",
  bind_host: "0.0.0.0",
  port: 18080,
  managed_by_desktop: false,
  restart_required: false,
  admin_url: "http://127.0.0.1:18080/admin/",
};

describe("服务配置草稿", () => {
  it("缺字段时回落到既有默认值", () => {
    expect(toServiceDraft(null)).toEqual({ access_mode: "localhost", port: DEFAULT_PORT });
    expect(toServiceDraft({ access_mode: "lan" })).toEqual({ access_mode: "lan", port: DEFAULT_PORT });
  });

  it("保存请求只提交 access_mode 与数值端口", () => {
    expect(buildServiceUpdatePayload({ access_mode: "lan", port: 19000 })).toEqual({
      access_mode: "lan",
      port: 19000,
    });
  });

  it("监听地址文案把 0.0.0.0 识别为局域网访问", () => {
    expect(bindHostLabel("0.0.0.0")).toBe("0.0.0.0（局域网访问）");
    expect(bindHostLabel("127.0.0.1")).toBe("127.0.0.1（仅本地访问）");
    expect(bindHostLabel(undefined)).toBe("127.0.0.1（仅本地访问）");
  });

  it("脏检查只在草稿偏离已提交数据时为真", () => {
    expect(isServiceDraftDirty(SETTINGS, { access_mode: "lan", port: 18080 })).toBe(false);
    expect(isServiceDraftDirty(SETTINGS, { access_mode: "localhost", port: 18080 })).toBe(true);
    expect(isServiceDraftDirty(SETTINGS, { access_mode: "lan", port: 19000 })).toBe(true);
    expect(isServiceDraftDirty(null, { access_mode: "lan", port: 19000 })).toBe(false);
  });

  it("重启跳转优先使用结果地址，其次已提交配置，最后 /admin/", () => {
    expect(restartRedirectUrl("http://127.0.0.1:9000/admin/", SETTINGS.admin_url)).toBe(
      "http://127.0.0.1:9000/admin/",
    );
    expect(restartRedirectUrl(undefined, SETTINGS.admin_url)).toBe(SETTINGS.admin_url);
    expect(restartRedirectUrl(undefined, undefined)).toBe("/admin/");
  });
});

describe("代理设置草稿", () => {
  it("解析字符串键值，非法汇率回落默认值", () => {
    expect(
      toProxyDraft({ settings: { intercept_probe_requests: "true", usd_cny_rate: "7.5" } }),
    ).toEqual({ intercept_probe_requests: true, usd_cny_rate: 7.5 });

    expect(toProxyDraft({ settings: { intercept_probe_requests: "false" } })).toEqual({
      intercept_probe_requests: false,
      usd_cny_rate: DEFAULT_USD_CNY_RATE,
    });

    expect(toProxyDraft({ settings: { usd_cny_rate: "abc" } }).usd_cny_rate).toBe(DEFAULT_USD_CNY_RATE);
    expect(toProxyDraft({ settings: { usd_cny_rate: "0" } }).usd_cny_rate).toBe(DEFAULT_USD_CNY_RATE);
    expect(toProxyDraft(null)).toEqual({
      intercept_probe_requests: false,
      usd_cny_rate: DEFAULT_USD_CNY_RATE,
    });
  });

  it("保存载荷把值转成字符串", () => {
    expect(
      buildProxyUpdatePayload("intercept_probe_requests", {
        intercept_probe_requests: true,
        usd_cny_rate: 7.25,
      }),
    ).toEqual({ key: "intercept_probe_requests", value: "true" });

    expect(
      buildProxyUpdatePayload("usd_cny_rate", { intercept_probe_requests: false, usd_cny_rate: 7.3 }),
    ).toEqual({ key: "usd_cny_rate", value: "7.3" });
  });

  it("汇率非法时保存仍回落到默认值", () => {
    expect(
      buildProxyUpdatePayload("usd_cny_rate", {
        intercept_probe_requests: false,
        usd_cny_rate: Number.NaN,
      }),
    ).toEqual({ key: "usd_cny_rate", value: String(DEFAULT_USD_CNY_RATE) });
  });

  it("脏检查比较布尔与数值", () => {
    const committed: ProxySettingsResponse = {
      settings: { intercept_probe_requests: "true", usd_cny_rate: "7.25" },
    };
    expect(isProxyDraftDirty(committed, { intercept_probe_requests: true, usd_cny_rate: 7.25 })).toBe(false);
    expect(isProxyDraftDirty(committed, { intercept_probe_requests: false, usd_cny_rate: 7.25 })).toBe(true);
    expect(isProxyDraftDirty(committed, { intercept_probe_requests: true, usd_cny_rate: 7.3 })).toBe(true);
    expect(isProxyDraftDirty(null, { intercept_probe_requests: true, usd_cny_rate: 7.25 })).toBe(false);
  });
});

describe("toOwnerOptions", () => {
  it("把 /users/options 行映射为下拉选项", () => {
    expect(
      toOwnerOptions([
        { id: "alice", name: "alice" },
        { id: 2, name: null },
        { id: 3 },
      ]),
    ).toEqual([
      { value: "alice", label: "alice" },
      { value: "2", label: "2" },
      { value: "3", label: "3" },
    ]);
    expect(toOwnerOptions(null)).toEqual([]);
    expect(toOwnerOptions({})).toEqual([]);
  });
});

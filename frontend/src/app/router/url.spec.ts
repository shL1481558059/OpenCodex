import { describe, expect, it } from "vitest";
import { normalizeInternalPath } from "./url";

describe("normalizeInternalPath", () => {
  it("去掉 BASE_URL 前缀", () => {
    expect(normalizeInternalPath("/admin/channels", "/admin/")).toBe("/channels");
    expect(normalizeInternalPath("/admin/", "/admin/")).toBe("/");
  });

  it("已归一化路径保持不变", () => {
    expect(normalizeInternalPath("/logs", "/admin/")).toBe("/logs");
  });

  it("拒绝外部与协议相对地址", () => {
    expect(normalizeInternalPath("https://evil.example", "/admin/")).toBeNull();
    expect(normalizeInternalPath("//evil.example", "/admin/")).toBeNull();
    expect(normalizeInternalPath("channels", "/admin/")).toBeNull();
    expect(normalizeInternalPath(undefined, "/admin/")).toBeNull();
  });

  it("base 为根时不做裁剪", () => {
    expect(normalizeInternalPath("/logs", "/")).toBe("/logs");
  });
});

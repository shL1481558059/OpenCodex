import { describe, expect, it } from "vitest";
import { buildChannelExportPayload, parseChannelImportContent } from "./channelImport";

describe("parseChannelImportContent", () => {
  it("解析 channels 数组并保留字段", () => {
    const result = parseChannelImportContent(
      JSON.stringify({ channels: [{ id: "c1", name: "渠道", baseurl: "https://example.com" }] })
    );
    expect(result.ok).toBe(true);
    if (result.ok) {
      expect(result.channels).toHaveLength(1);
    }
  });

  it("支持顶层数组格式", () => {
    const result = parseChannelImportContent(
      JSON.stringify([{ id: "c1", name: "渠道", baseurl: "http://example.com" }])
    );
    expect(result.ok).toBe(true);
  });

  it("缺少 channels 数组时给出中文提示", () => {
    const result = parseChannelImportContent(JSON.stringify({ foo: [] }));
    expect(result).toEqual({ ok: false, message: "导入文件格式不正确：缺少 channels 数组" });
  });

  it("缺少必填字段时指出第几个渠道", () => {
    const result = parseChannelImportContent(
      JSON.stringify({ channels: [{ id: "c1", name: "渠道", baseurl: "https://example.com" }, { id: "", name: "x", baseurl: "https://x" }] })
    );
    expect(result).toEqual({
      ok: false,
      message: "导入文件第 2 个渠道缺少必填字段（id / name / baseurl）"
    });
  });

  it("baseurl 协议非法时提示", () => {
    const result = parseChannelImportContent(
      JSON.stringify({ channels: [{ id: "c1", name: "渠道", baseurl: "ftp://example.com" }] })
    );
    expect(result).toEqual({
      ok: false,
      message: "导入文件第 1 个渠道的 baseurl 必须以 http:// 或 https:// 开头"
    });
  });

  it("JSON 解析失败时返回原始错误文案", () => {
    const result = parseChannelImportContent("{not json");
    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.message.length).toBeGreaterThan(0);
    }
  });
});

describe("buildChannelExportPayload", () => {
  it("生成带时间戳与类型的导出结构", () => {
    const payload = buildChannelExportPayload([{ id: "c1" }], "2026-01-01T00:00:00.000Z");
    expect(payload).toEqual({
      exported_at: "2026-01-01T00:00:00.000Z",
      type: "channels",
      channels: [{ id: "c1" }]
    });
  });
});

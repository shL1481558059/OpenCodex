import { describe, expect, it } from "vitest";
import {
  MODEL_MATCH_TYPE_LABELS,
  canConfirmCatalogImport,
  catalogImportDialogTitle,
  formatModelMatchType,
  formatModelPrice,
  isSyncUpToDate,
  modelMatchPatternList,
  modelPricingSummary,
  nextProviderSortOrder,
  normalizeModelMatchPatternList,
  normalizeProviderCode,
  validateProviderDraft,
} from "./modelCatalogPresentation";

describe("匹配展示", () => {
  it("匹配类型有中文文案，未知值原样返回", () => {
    expect(formatModelMatchType("exact")).toBe("精确");
    expect(formatModelMatchType("prefix")).toBe("前缀");
    expect(formatModelMatchType("suffix")).toBe("后缀");
    expect(formatModelMatchType("contains")).toBe("包含");
    expect(formatModelMatchType("regex")).toBe("regex");
    expect(formatModelMatchType("")).toBe("-");
    expect(formatModelMatchType(null)).toBe("-");
    expect(Object.keys(MODEL_MATCH_TYPE_LABELS)).toHaveLength(4);
  });

  it("匹配键去重、去空白并兼容单值字段", () => {
    expect(normalizeModelMatchPatternList([" a ", "a", "", "b"])).toEqual(["a", "b"]);
    expect(normalizeModelMatchPatternList(" solo ")).toEqual(["solo"]);
    expect(modelMatchPatternList({ match_patterns: ["a", "b"], match_pattern: "a" })).toEqual(["a", "b"]);
    expect(modelMatchPatternList({ match_pattern: "legacy-" })).toEqual(["legacy-"]);
    expect(modelMatchPatternList({})).toEqual([]);
  });
});

describe("价格摘要", () => {
  const baseRule = { billing_item: "input", billing_mode: "per_million_tokens", unit_price: 1.5, enabled: true };

  it("没有启用规则显示占位符", () => {
    expect(modelPricingSummary(null, "input")).toBe("-");
    expect(modelPricingSummary({ pricing: { rules: [] } }, "input")).toBe("-");
    expect(modelPricingSummary({ pricing: { rules: [{ ...baseRule, enabled: false }] } }, "input")).toBe("-");
    expect(modelPricingSummary({ pricing: { rules: [baseRule] } }, "output")).toBe("-");
  });

  it("按次计费追加 / 次", () => {
    expect(
      modelPricingSummary({ pricing: { rules: [{ ...baseRule, billing_mode: "per_request", unit_price: 2 }] } }, "input"),
    ).toBe("2 / 次");
  });

  it("窗口档在峰谷开启时显示峰/谷", () => {
    const pricing = {
      time_zone: "Asia/Shanghai",
      off_peak_windows: [{ start: "22:00", end: "06:00", days: [] }],
      rules: [{ ...baseRule, billing_mode: "tiered_tokens", off_peak_enabled: true }],
    };
    expect(modelPricingSummary({ pricing }, "input")).toBe("窗口档（峰/谷）");
    expect(
      modelPricingSummary({ pricing: { ...pricing, off_peak_windows: [] } }, "input"),
    ).toBe("窗口档");
  });

  it("峰谷单价同时展示", () => {
    const pricing = {
      time_zone: "UTC",
      off_peak_windows: [{ start: "00:00", end: "08:00", days: [1] }],
      rules: [{ ...baseRule, unit_price: 3, off_peak_enabled: true, off_peak_unit_price: 1.5 }],
    };
    expect(modelPricingSummary({ pricing }, "input")).toBe("3 峰 / 1.5 谷");
    expect(formatModelPrice(0.123456789)).toBe("0.12345679");
    expect(formatModelPrice(null)).toBe("0");
  });
});

describe("供应商草稿校验", () => {
  it("归一化编码并返回名称", () => {
    expect(validateProviderDraft({ code: " OpenAI ", name: " OpenAI " })).toEqual({
      code: "openai",
      name: "OpenAI",
    });
    expect(normalizeProviderCode(" My.Provider_1 ")).toBe("my.provider_1");
  });

  it("非法输入抛出与旧实现一致的中文文案", () => {
    expect(() => validateProviderDraft({ code: "  ", name: "x" })).toThrow("供应商编码不能为空");
    expect(() => validateProviderDraft({ code: "Open AI", name: "x" })).toThrow(
      "供应商编码仅支持字母、数字、点、下划线和连字符",
    );
    expect(() => validateProviderDraft({ code: "openai", name: " " })).toThrow("显示名称不能为空");
  });

  it("新增供应商排序值取当前最大值 + 10", () => {
    expect(nextProviderSortOrder([])).toBe(10);
    expect(nextProviderSortOrder([{ sort_order: 10 }, { sort_order: 30 }, {}])).toBe(40);
  });
});

describe("导入对话框派生状态", () => {
  it("标题随来源变化", () => {
    expect(catalogImportDialogTitle("sync")).toBe("同步最新模型");
    expect(catalogImportDialogTitle("overwrite")).toBe("覆盖已有模型");
    expect(catalogImportDialogTitle("file")).toBe("导入模型目录");
    expect(catalogImportDialogTitle(null)).toBe("导入模型目录");
  });

  it("增量同步没有新增模型即视为已是最新", () => {
    expect(isSyncUpToDate({ models: { created: 0 }, created_model_keys: [] })).toBe(true);
    expect(isSyncUpToDate({ models: { created: 1 }, created_model_keys: ["a"] })).toBe(false);
    expect(isSyncUpToDate({ models: { created: 0 }, created_model_keys: ["a"] })).toBe(false);
    expect(isSyncUpToDate(null)).toBe(false);
  });

  it("只有预览态且文件/覆盖确认齐全才允许确认导入", () => {
    const base = { phase: "preview", origin: "file", document: { models: [] }, overwriteConfirmed: false };
    expect(canConfirmCatalogImport(base)).toBe(true);
    expect(canConfirmCatalogImport({ ...base, document: null })).toBe(false);
    expect(canConfirmCatalogImport({ ...base, phase: "confirm" })).toBe(false);
    expect(canConfirmCatalogImport({ ...base, origin: "overwrite" })).toBe(false);
    expect(canConfirmCatalogImport({ ...base, origin: "overwrite", overwriteConfirmed: true })).toBe(true);
    expect(canConfirmCatalogImport({ ...base, origin: "sync" })).toBe(true);
    expect(canConfirmCatalogImport(null)).toBe(false);
  });
});

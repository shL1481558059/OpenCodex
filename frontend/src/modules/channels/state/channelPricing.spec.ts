import { describe, expect, it } from "vitest";
import {
  catalogSourceLabel,
  channelMatchPatternList,
  channelPricingRowKey,
  contextWindowSummary,
  formatChannelPricingModel,
  formatPrice,
  normalizeChannelMatchPatternList,
  pricingRuleSummary
} from "./channelPricing";

const model = {
  model_key: "gpt-4o",
  display_name: "GPT-4o",
  provider_code: "openai",
  catalog: { context_window: 128000 },
  capabilities: { context_window: 64000 },
  pricing: {
    currency: "USD",
    time_zone: "UTC",
    off_peak_windows: [{ start: "00:00", end: "08:00" }],
    rules: [
      { billing_item: "input", billing_mode: "per_million_tokens", unit_price: 2.5, enabled: true },
      {
        billing_item: "output",
        billing_mode: "per_million_tokens",
        unit_price: 10,
        off_peak_enabled: true,
        off_peak_unit_price: 5,
        enabled: true
      },
      { billing_item: "cache_read", billing_mode: "tiered_tokens", enabled: true },
      {
        billing_item: "cache_write",
        billing_mode: "tiered_tokens",
        off_peak_enabled: true,
        enabled: true
      }
    ]
  }
};

describe("channelPricingRowKey", () => {
  it("请求模型 + 上游模型", () => {
    expect(channelPricingRowKey({ request_model: "a", upstream_model: "b" })).toBe("a|b");
    expect(channelPricingRowKey(null)).toBe("|");
  });
});

describe("catalogSourceLabel", () => {
  it("渠道覆盖 -> 全局 -> 默认", () => {
    expect(catalogSourceLabel({ request_model: "a", override_model: { catalog: { x: 1 } } })).toBe("渠道");
    expect(catalogSourceLabel({ request_model: "a", global_model: { catalog: { x: 1 } } })).toBe("全局");
    expect(catalogSourceLabel({ request_model: "a" })).toBe("默认");
  });
});

describe("formatChannelPricingModel", () => {
  it("展示供应商 / 模型与匹配规则", () => {
    expect(
      formatChannelPricingModel({
        request_model: "gpt-4o",
        override_model: { match_patterns: ["gpt-4o", "gpt-4*"] },
        global_model: model
      })
    ).toBe("openai / gpt-4o / GPT-4o（gpt-4o / gpt-4*）");
  });

  it("无模型时返回 -", () => {
    expect(formatChannelPricingModel({ request_model: "a" })).toBe("-");
  });
});

describe("contextWindowSummary / pricingRuleSummary / formatPrice", () => {
  it("上下文窗口优先 catalog", () => {
    expect(contextWindowSummary(model)).toBe("128,000");
    expect(contextWindowSummary({ capabilities: { context_window: 64000 } })).toBe("64,000");
    expect(contextWindowSummary({})).toBe("未设置");
  });

  it("按计费模式输出摘要", () => {
    expect(pricingRuleSummary(model, "input")).toBe("2.5");
    expect(pricingRuleSummary(model, "output")).toBe("10 峰 / 5 谷");
    expect(pricingRuleSummary(model, "cache_read")).toBe("窗口档");
    expect(pricingRuleSummary(model, "cache_write")).toBe("窗口档（峰/谷）");
    expect(pricingRuleSummary(model, "missing")).toBe("-");
  });

  it("价格展示去掉多余小数 0", () => {
    expect(formatPrice(10)).toBe("10");
    expect(formatPrice(2.5)).toBe("2.5");
    expect(formatPrice(0.100000001)).toBe("0.1");
    expect(formatPrice(null)).toBe("0");
  });
});

describe("match pattern helpers", () => {
  it("兼容 match_patterns / match_pattern 并去重", () => {
    expect(normalizeChannelMatchPatternList(["a", " a ", "", null])).toEqual(["a"]);
    expect(channelMatchPatternList({ match_patterns: ["a", "b"] })).toEqual(["a", "b"]);
    expect(channelMatchPatternList({ match_pattern: "single" })).toEqual(["single"]);
  });
});

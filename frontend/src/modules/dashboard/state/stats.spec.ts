import { describe, expect, it } from "vitest";
import {
  buildSummaryCards,
  createDefaultStats,
  createDefaultSummary,
  normalizeStatsResponse,
} from "./stats";
import type { StatsResponse } from "../types";

function makeStatsResponse(patch: Partial<StatsResponse> = {}): StatsResponse {
  return {
    range: "6h",
    start: "2026-12-05 00:00",
    end: "2026-12-05 06:00",
    granularity_minutes: 5,
    currency_rate: 7,
    summary: {
      request_count: 10,
      success_count: 9,
      recent_1h_request_count: 3,
      input_tokens: 1000,
      cached_tokens: 200,
      output_tokens: 300,
      total_tokens: 1300,
      recent_1h_tokens: 400,
      cost: 7,
      recent_1h_cost: 2.1,
      cost_cny: 49,
      cost_usd: 7,
      recent_1h_cost_cny: 14.7,
      recent_1h_cost_usd: 2.1,
      rpm: 1.5,
      tpm: 200,
    },
    points: [],
    model_distribution: [],
    error_distribution: [],
    ...patch,
  };
}

describe("normalizeStatsResponse", () => {
  it("空响应返回默认值（保留 fallback range）", () => {
    const stats = normalizeStatsResponse(undefined, "24h");
    expect(stats.range).toBe("24h");
    expect(stats.currencyRate).toBe(7.25);
    expect(stats.granularityMinutes).toBe(1);
    expect(stats.summary).toEqual(createDefaultSummary());
    expect(stats.points).toEqual([]);
  });

  it("补齐缺失字段并保留服务端 range", () => {
    const stats = normalizeStatsResponse(
      makeStatsResponse({ summary: { ...createDefaultSummary(), request_count: 5 } }),
      "1h",
    );
    expect(stats.range).toBe("6h");
    expect(stats.currencyRate).toBe(7);
    expect(stats.granularityMinutes).toBe(5);
    expect(stats.summary.request_count).toBe(5);
    expect(stats.summary.total_tokens).toBe(0);
  });

  it("缺失数组字段回落为空数组", () => {
    const raw = makeStatsResponse();
    const stats = normalizeStatsResponse({
      ...raw,
      points: undefined as unknown as StatsResponse["points"],
      model_distribution: undefined as unknown as StatsResponse["model_distribution"],
    });
    expect(stats.points).toEqual([]);
    expect(stats.modelDistribution).toEqual([]);
  });
});

describe("buildSummaryCards", () => {
  it("生成 5 张卡片且文案与旧页面一致", () => {
    const summary = makeStatsResponse().summary;
    const cards = buildSummaryCards(summary, 7);
    expect(cards.map((card) => card.key)).toEqual(["requests", "tokens", "cost", "rpm", "tpm"]);
    expect(cards.map((card) => card.title)).toEqual(["总请求数", "总 TOKEN 数", "总计费", "RPM", "TPM"]);
    expect(cards[0]?.value).toBe("10");
    expect(cards[0]?.meta).toBe("成功: 9  近 1 小时: 3");
    expect(cards[1]?.value).toBe("1,300");
    expect(cards[1]?.meta).toBe("输入: 1,000  缓存: 200  输出: 300");
    expect(cards[2]?.value).toBe("¥49.00/$7.00");
    expect(cards[2]?.meta).toBe("近 1 小时: ¥14.70/$2.10");
    expect(cards[3]?.value).toBe("1.5");
    expect(cards[4]?.meta).toBe("每分钟 Token 数");
    expect(cards.map((card) => card.tone)).toEqual(["blue", "cyan", "green", "green", "red"]);
  });

  it("默认汇总也能渲染为 0", () => {
    const cards = buildSummaryCards(createDefaultSummary(), 7.25);
    expect(cards[0]?.value).toBe("0");
    expect(cards[2]?.value).toBe("¥0.00/$0.00");
  });
});

describe("createDefaultStats", () => {
  it("可指定范围", () => {
    expect(createDefaultStats("30d").range).toBe("30d");
    expect(createDefaultStats().range).toBe("1h");
  });
});

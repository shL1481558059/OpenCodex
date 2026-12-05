import { describe, expect, it } from "vitest";
import {
  buildCacheChartOption,
  buildCostChartOption,
  buildErrorDistributionChartOption,
  buildModelDistributionChartOption,
  buildRpmChartOption,
  buildTokenChartOption,
  buildTtftChartOption,
  resolveChartTheme,
} from "./chartOptions";
import type { StatsPoint } from "../types";

interface OptionShape {
  xAxis?: { data?: string[]; axisLabel?: { color?: string } };
  yAxis?: { min?: number; max?: number; axisLabel?: { formatter?: (value: number) => string; color?: string } };
  tooltip?: { formatter?: (params: unknown) => string; backgroundColor?: string };
  series?: Array<{ name?: string; data?: Array<number | null>; type?: string; itemStyle?: { color?: string } }>;
  title?: { text?: string };
  legend?: unknown;
}

function asOption(option: unknown): OptionShape {
  return option as OptionShape;
}

const POINTS: StatsPoint[] = [
  {
    time: "2026-12-05T10:00:00+08:00",
    cost: 1,
    cost_cny: 7,
    cost_usd: 1,
    input_tokens: 1000,
    cached_tokens: 200,
    output_tokens: 300,
    avg_ttft_ms: 120,
    cache_hit_rate: 0.25,
    rpm: 2,
  },
  {
    time: "2026-12-05T10:05:00+08:00",
    cost: 2,
    cost_cny: 14,
    cost_usd: 2,
    input_tokens: 2000,
    cached_tokens: 400,
    output_tokens: 600,
    avg_ttft_ms: null,
    cache_hit_rate: null,
    rpm: 4,
  },
];

describe("resolveChartTheme", () => {
  it("深浅色输出不同配色", () => {
    expect(resolveChartTheme(false).textColor).toBe("#64748b");
    expect(resolveChartTheme(true).textColor).toBe("#94a3b8");
    expect(resolveChartTheme(true).tooltipBg).toBe("#1e232d");
    expect(resolveChartTheme(false).pieBorderColor).toBe("#ffffff");
  });
});

describe("buildCostChartOption", () => {
  it("CNY 使用 cost_cny 且默认两位精度", () => {
    const option = asOption(buildCostChartOption({ points: POINTS, range: "1h", isDark: false, currency: "CNY" }));
    expect(option.xAxis?.data).toEqual(["10:00", "10:05"]);
    expect(option.series?.[0]?.data).toEqual([7, 14]);
    expect(option.series?.[0]?.itemStyle?.color).toBe("#409EFF");
    const formatter = option.yAxis?.axisLabel?.formatter;
    expect(formatter?.(7)).toBe("¥7.00");
  });

  it("USD 使用 cost_usd", () => {
    const option = asOption(buildCostChartOption({ points: POINTS, range: "7d", isDark: true, currency: "USD" }));
    expect(option.xAxis?.data).toEqual(["12-05 10:00", "12-05 10:05"]);
    expect(option.series?.[0]?.data).toEqual([1, 2]);
    expect(option.yAxis?.axisLabel?.formatter?.(1)).toBe("$1.00");
    expect(option.xAxis?.axisLabel?.color).toBe("#94a3b8");
  });

  it("数值都 <=1 时使用六位精度", () => {
    const option = asOption(
      buildCostChartOption({
        points: [{ ...POINTS[0], cost_cny: 0.5, cost_usd: 0.07 }],
        range: "1h",
        isDark: false,
        currency: "CNY",
      }),
    );
    expect(option.yAxis?.axisLabel?.formatter?.(0.5)).toBe("¥0.500000");
  });

  it("tooltip 带币种与精度", () => {
    const option = asOption(buildCostChartOption({ points: POINTS, range: "1h", isDark: false, currency: "CNY" }));
    expect(option.tooltip?.formatter?.([{ axisValue: "10:00", value: 7 }])).toBe("10:00<br/>¥7.00");
  });
});

describe("buildTokenChartOption", () => {
  it("K 单位换算并保留三条线名称", () => {
    const option = asOption(buildTokenChartOption({ points: POINTS, range: "1h", isDark: false, unit: "K" }));
    expect(option.series?.map((series) => series.name)).toEqual(["输入", "缓存", "输出"]);
    expect(option.series?.[0]?.data).toEqual([1, 2]);
    expect(option.series?.[1]?.data).toEqual([0.2, 0.4]);
    expect(option.series?.[2]?.data).toEqual([0.3, 0.6]);
    expect(option.yAxis?.axisLabel?.formatter?.(1)).toBe("1K");
  });

  it("M 单位换算", () => {
    const option = asOption(buildTokenChartOption({ points: POINTS, range: "1h", isDark: false, unit: "M" }));
    expect(option.series?.[0]?.data).toEqual([0.001, 0.002]);
    expect(option.yAxis?.axisLabel?.formatter?.(0.001)).toBe("0.001M");
  });
});

describe("buildTtftChartOption / buildCacheChartOption / buildRpmChartOption", () => {
  it("TTFT 空点保留 null 且不连接", () => {
    const option = asOption(buildTtftChartOption({ points: POINTS, range: "1h", isDark: false }));
    expect(option.series?.[0]?.data).toEqual([120, null]);
    expect(option.tooltip?.formatter?.([{ axisValue: "10:05", value: null }])).toBe("10:05<br/>-");
    expect(option.tooltip?.formatter?.([{ axisValue: "10:00", value: 120 }])).toBe("10:00<br/>120 ms");
  });

  it("缓存命中率转换为百分比并固定 0-100", () => {
    const option = asOption(buildCacheChartOption({ points: POINTS, range: "1h", isDark: false }));
    expect(option.series?.[0]?.data).toEqual([25, null]);
    expect(option.yAxis?.min).toBe(0);
    expect(option.yAxis?.max).toBe(100);
    expect(option.yAxis?.axisLabel?.formatter?.(25)).toBe("25%");
  });

  it("RPM 使用 rpm 字段", () => {
    const option = asOption(buildRpmChartOption({ points: POINTS, range: "1h", isDark: false }));
    expect(option.series?.[0]?.data).toEqual([2, 4]);
    expect(option.series?.[0]?.itemStyle?.color).toBe("#909399");
  });
});

describe("分布图", () => {
  it("模型分布为空时展示空状态标题", () => {
    const option = asOption(buildModelDistributionChartOption([], false));
    expect(option.title?.text).toBe("暂无模型请求");
    expect(option.series).toEqual([]);
  });

  it("模型分布映射 name/value", () => {
    const option = asOption(
      buildModelDistributionChartOption(
        [
          { model: "gpt-5", count: 3 },
          { model: "claude", count: 1 },
        ],
        false,
      ),
    );
    expect(option.title).toEqual({ show: false });
    expect(option.series?.[0]?.data).toEqual([
      { name: "gpt-5", value: 3 },
      { name: "claude", value: 1 },
    ]);
    expect(option.series?.[0]?.type).toBe("pie");
  });

  it("错误分布为空时展示空状态标题", () => {
    const option = asOption(buildErrorDistributionChartOption([], true));
    expect(option.title?.text).toBe("暂无错误数据");
  });

  it("错误分布按状态码分堆叠柱、渠道为 X 轴", () => {
    const option = asOption(
      buildErrorDistributionChartOption(
        [
          { channel_id: "c1", channel_name: "渠道A", status_code: 500, count: 2 },
          { channel_id: "c1", channel_name: "渠道A", status_code: 429, count: 1 },
          { channel_id: "c2", channel_name: "渠道B", status_code: 500, count: 4 },
        ],
        false,
      ),
    );
    expect(option.xAxis?.data).toEqual(["渠道A", "渠道B"]);
    expect(option.series?.map((series) => series.name)).toEqual(["429", "500"]);
    const series500 = option.series?.find((series) => series.name === "500");
    expect(series500?.data).toEqual([2, 4]);
    const series429 = option.series?.find((series) => series.name === "429");
    expect(series429?.data).toEqual([1, 0]);
  });
});

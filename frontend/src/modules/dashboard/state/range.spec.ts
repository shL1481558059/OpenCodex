import { describe, expect, it } from "vitest";
import {
  DEFAULT_DASHBOARD_RANGE,
  defaultCustomRange,
  isSameDashboardRange,
  isValidCustomRange,
  parseDashboardQuery,
  selectDashboardRange,
  stripDashboardQuery,
  toDashboardQuery,
  toStatsQuery,
  validateCustomRange,
} from "./range";

const NOW = new Date("2026-12-05T10:00:00+08:00").getTime();

describe("parseDashboardQuery", () => {
  it("缺省/非法 range 回退到 1h", () => {
    expect(parseDashboardQuery({}, NOW).range).toBe(DEFAULT_DASHBOARD_RANGE);
    expect(parseDashboardQuery(null, NOW).range).toBe(DEFAULT_DASHBOARD_RANGE);
    expect(parseDashboardQuery({ range: "2h" }, NOW).range).toBe("1h");
    expect(parseDashboardQuery({ range: ["7d"] }, NOW).range).toBe("7d");
  });

  it("预设范围忽略 start/end", () => {
    expect(parseDashboardQuery({ range: "24h", start: "1", end: "2" }, NOW)).toEqual({
      range: "24h",
      customStart: null,
      customEnd: null,
    });
  });

  it("custom 从秒恢复为毫秒", () => {
    expect(parseDashboardQuery({ range: "custom", start: "100", end: "200" }, NOW)).toEqual({
      range: "custom",
      customStart: 100_000,
      customEnd: 200_000,
    });
  });

  it("custom 缺失/逆序/非数字时回退到最近一小时", () => {
    const [start, end] = defaultCustomRange(NOW);
    const expected = { range: "custom", customStart: start, customEnd: end };
    expect(parseDashboardQuery({ range: "custom" }, NOW)).toEqual(expected);
    expect(parseDashboardQuery({ range: "custom", start: "200", end: "100" }, NOW)).toEqual(expected);
    expect(parseDashboardQuery({ range: "custom", start: "abc", end: "100" }, NOW)).toEqual(expected);
    expect(parseDashboardQuery({ range: "custom", start: "-1", end: "100" }, NOW)).toEqual(expected);
  });

  it("数组形式的 query 取首值", () => {
    expect(parseDashboardQuery({ range: "custom", start: ["100", "1"], end: ["200"] }, NOW)).toEqual({
      range: "custom",
      customStart: 100_000,
      customEnd: 200_000,
    });
  });
});

describe("toDashboardQuery / toStatsQuery", () => {
  it("预设范围只序列化 range", () => {
    expect(toDashboardQuery({ range: "6h", customStart: null, customEnd: null })).toEqual({ range: "6h" });
    expect(toStatsQuery({ range: "6h", customStart: null, customEnd: null })).toEqual({ range: "6h" });
  });

  it("custom 序列化为秒级 start/end", () => {
    const state = { range: "custom" as const, customStart: 1_000_999, customEnd: 2_000_999 };
    expect(toDashboardQuery(state)).toEqual({ range: "custom", start: "1000", end: "2000" });
    expect(toStatsQuery(state)).toEqual({ range: "custom", start: 1000, end: 2000 });
  });

  it("custom 非法窗口不写 start/end", () => {
    const state = { range: "custom" as const, customStart: 2_000_000, customEnd: 1_000_000 };
    expect(toDashboardQuery(state)).toEqual({ range: "custom" });
    expect(toStatsQuery(state)).toEqual({ range: "custom" });
  });

  it("query -> 状态 -> query 往返稳定", () => {
    const state = parseDashboardQuery({ range: "custom", start: "1700000000", end: "1700003600" }, NOW);
    expect(toDashboardQuery(state)).toEqual({ range: "custom", start: "1700000000", end: "1700003600" });
  });
});

describe("selectDashboardRange", () => {
  it("切换到预设范围清空自定义窗口", () => {
    const current = { range: "custom" as const, customStart: 1000, customEnd: 2000 };
    expect(selectDashboardRange(current, "7d", NOW)).toEqual({ range: "7d", customStart: null, customEnd: null });
  });

  it("切到 custom 保留已有有效窗口", () => {
    const current = { range: "1h" as const, customStart: 1000, customEnd: 2000 };
    expect(selectDashboardRange(current, "custom", NOW)).toEqual({
      range: "custom",
      customStart: 1000,
      customEnd: 2000,
    });
  });

  it("切到 custom 无有效窗口时使用默认最近一小时", () => {
    const [start, end] = defaultCustomRange(NOW);
    expect(selectDashboardRange({ range: "1h", customStart: null, customEnd: null }, "custom", NOW)).toEqual({
      range: "custom",
      customStart: start,
      customEnd: end,
    });
  });
});

describe("校验与工具函数", () => {
  it("isValidCustomRange", () => {
    expect(isValidCustomRange(1000, 2000)).toBe(true);
    expect(isValidCustomRange(2000, 1000)).toBe(false);
    expect(isValidCustomRange(null, 2000)).toBe(false);
    expect(isValidCustomRange(1000, 1000)).toBe(false);
  });

  it("validateCustomRange 返回旧页面提示文案", () => {
    expect(validateCustomRange(1000, 2000)).toBeNull();
    expect(validateCustomRange(2000, 1000)).toBe("开始时间必须早于结束时间");
    expect(validateCustomRange(Number.NaN, 1000)).toBe("请选择完整的时间范围");
    expect(validateCustomRange(null, 1000)).toBeNull();
  });

  it("isSameDashboardRange", () => {
    const left = { range: "custom" as const, customStart: 1, customEnd: 2 };
    expect(isSameDashboardRange(left, { ...left })).toBe(true);
    expect(isSameDashboardRange(left, { ...left, customEnd: 3 })).toBe(false);
    expect(isSameDashboardRange({ range: "1h", customStart: null, customEnd: null }, { range: "6h", customStart: null, customEnd: null })).toBe(false);
  });

  it("stripDashboardQuery 只保留非仪表盘参数", () => {
    expect(stripDashboardQuery({ range: "1h", start: "1", end: "2", foo: "bar", empty: "" })).toEqual({ foo: "bar" });
  });
});

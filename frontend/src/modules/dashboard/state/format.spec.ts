import { describe, expect, it } from "vitest";
import {
  errorStatusCodeClass,
  formatCompactNumber,
  formatCurrencyNumber,
  formatDashboardTimeLabel,
  formatDualCurrency,
  formatErrorTime,
  formatInteger,
  formatModelPair,
  parseDashboardTime,
  toTimeLabels,
} from "./format";

describe("数字格式化", () => {
  it("formatInteger 四舍五入后千分位", () => {
    expect(formatInteger(1234567)).toBe("1,234,567");
    expect(formatInteger(1.6)).toBe("2");
    expect(formatInteger(undefined)).toBe("0");
  });

  it("formatCompactNumber 整数走千分位、小数保留两位", () => {
    expect(formatCompactNumber(1200)).toBe("1,200");
    expect(formatCompactNumber(12.345)).toBe("12.35");
    expect(formatCompactNumber(0)).toBe("0");
  });

  it("formatCurrencyNumber 固定两位小数", () => {
    expect(formatCurrencyNumber(1.005)).toBe("1.01");
    expect(formatCurrencyNumber(0)).toBe("0.00");
  });

  it("formatDualCurrency 双币种，缺失美元时按汇率换算", () => {
    expect(formatDualCurrency(7.25, 1, 7.25)).toBe("¥7.25/$1.00");
    expect(formatDualCurrency(7.25, undefined, 7.25)).toBe("¥7.25/$1.00");
    expect(formatDualCurrency(7.25, null, undefined)).toBe("¥7.25/$1.00");
  });
});

describe("模型与错误格式化", () => {
  it("formatModelPair 缺省用 - 兜底", () => {
    expect(formatModelPair({ model: "gpt-5", upstream_model: "gpt-5-up" })).toBe("gpt-5 / gpt-5-up");
    expect(formatModelPair(null)).toBe("- / -");
  });

  it("formatModelPair 将渠道作用域模型替换为渠道名，并保护不匹配的渠道", () => {
    const scopedModel =
      "ocxp-channel-0123456789abcdef0123456789abcdef/gpt-6.1-sol";

    expect(
      formatModelPair({
        model: scopedModel,
        upstream_model: "gpt-6.1-sol",
        channel_id: "01234567-89ab-cdef-0123-456789abcdef",
        channel_name: "主渠道",
      }),
    ).toBe("主渠道/gpt-6.1-sol / gpt-6.1-sol");
    expect(
      formatModelPair({
        model: scopedModel,
        upstream_model: "gpt-6.1-sol",
        channel_id: "fedcba98-7654-3210-0123-456789abcdef",
        channel_name: "主渠道",
      }),
    ).toBe(`${scopedModel} / gpt-6.1-sol`);
    expect(
      formatModelPair(
        { model: scopedModel, upstream_model: "gpt-6.1-sol" },
        {
          channel_id: "01234567-89ab-cdef-0123-456789abcdef",
          channel_name: "队列渠道",
        },
      ),
    ).toBe("队列渠道/gpt-6.1-sol / gpt-6.1-sol");
    expect(
      formatModelPair({
        model: scopedModel,
        upstream_model: "gpt-6.1-sol",
        channel_id: "01234567-89ab-cdef-0123-456789abcdef",
      }),
    ).toBe("gpt-6.1-sol / gpt-6.1-sol");
  });

  it("formatErrorTime 相对时间与日期时间", () => {
    const now = new Date("2026-12-05T12:00:00+08:00").getTime();
    const createdAt = now / 1000;
    expect(formatErrorTime(createdAt, now)).toBe("0 秒前");
    expect(formatErrorTime(createdAt - 30, now)).toBe("30 秒前");
    expect(formatErrorTime(createdAt - 90, now)).toBe("1 分钟前");
    expect(formatErrorTime(createdAt - 3_700, now)).toMatch(/^\d{1,2}-\d{2} \d{2}:\d{2}:\d{2}$/);
    expect(formatErrorTime(0, now)).toBe("-");
    expect(formatErrorTime("bad", now)).toBe("-");
  });

  it("errorStatusCodeClass 区分 4xx/5xx", () => {
    expect(errorStatusCodeClass(500)).toBe("dashboard-errors__code--5xx");
    expect(errorStatusCodeClass(429)).toBe("dashboard-errors__code--4xx");
    expect(errorStatusCodeClass(200)).toBe("");
    expect(errorStatusCodeClass(null)).toBe("");
  });
});

describe("时间标签", () => {
  it("parseDashboardTime 无时区按 Asia/Shanghai 解析", () => {
    const date = parseDashboardTime("2026-12-05 10:30:00");
    expect(date?.toISOString()).toBe("2026-12-05T02:30:00.000Z");
    expect(parseDashboardTime("")).toBeNull();
    expect(parseDashboardTime("not-a-date")).toBeNull();
  });

  it("短范围只显示时钟，长范围带日期", () => {
    expect(formatDashboardTimeLabel("2026-12-05T10:30:00+08:00", "1h")).toBe("10:30");
    expect(formatDashboardTimeLabel("2026-12-05T10:30:00+08:00", "7d")).toBe("12-05 10:30");
    expect(formatDashboardTimeLabel("2026-12-05T10:30:00Z", "24h")).toBe("18:30");
  });

  it("非法时间使用旧实现的字符串兜底", () => {
    expect(formatDashboardTimeLabel("2026-12-05T10:30:00-bad", "7d")).toBe("12-05 10:30");
    expect(formatDashboardTimeLabel("2026-12-05T10:30:00-bad", "1h")).toBe("10:30");
  });

  it("toTimeLabels 映射每个点", () => {
    expect(toTimeLabels([{ time: "2026-12-05T10:30:00+08:00" }, { time: "" }], "1h")).toEqual(["10:30", ""]);
  });
});

import { describe, expect, it } from "vitest";
import {
  applyLogTimePreset,
  buildLogFilterChips,
  buildLogListParams,
  buildLogStatsParams,
  cloneLogFilters,
  countAdvancedFilters,
  createDefaultLogFilters,
  isCustomLogTimeRangeValid,
  isSameLogFilters,
  logFilterSignature,
  normalizeLogFilterValue,
  resolveLogTimePresetRange
} from "./logFilters";

const NOW = Date.UTC(2026, 0, 2, 3, 4, 5);

describe("默认筛选与克隆", () => {
  it("默认时间窗为前后 3 小时，文本筛选为空", () => {
    const filters = createDefaultLogFilters(NOW);
    expect(filters.created_from?.getTime()).toBe(NOW - 3 * 60 * 60 * 1000);
    expect(filters.created_to?.getTime()).toBe(NOW + 3 * 60 * 60 * 1000);
    expect(filters.request_id).toBe("");
    expect(filters.model).toBe("");
  });

  it("cloneLogFilters 复制 Date，修改副本不影响原对象", () => {
    const filters = createDefaultLogFilters(NOW);
    const clone = cloneLogFilters(filters);
    expect(clone.created_from).not.toBe(filters.created_from);
    clone.created_from?.setTime(0);
    clone.model = "changed";
    expect(filters.created_from?.getTime()).toBe(NOW - 3 * 60 * 60 * 1000);
    expect(filters.model).toBe("");
  });
});

describe("时间范围 preset", () => {
  it("解析最近 N 小时与自定义", () => {
    const range = resolveLogTimePresetRange("6h", NOW);
    expect(range?.[0].getTime()).toBe(NOW - 6 * 60 * 60 * 1000);
    expect(range?.[1].getTime()).toBe(NOW);
    expect(resolveLogTimePresetRange("custom", NOW)).toBeNull();
  });

  it("applyLogTimePreset 原地写入目标对象", () => {
    const filters = createDefaultLogFilters();
    applyLogTimePreset(filters, "7d", NOW);
    expect(filters.created_from?.getTime()).toBe(NOW - 7 * 24 * 60 * 60 * 1000);
  });

  it("自定义范围必须两端齐全且开始早于结束", () => {
    const filters = createDefaultLogFilters(NOW);
    expect(isCustomLogTimeRangeValid(filters)).toBe(true);
    filters.created_to = new Date(filters.created_from!.getTime());
    expect(isCustomLogTimeRangeValid(filters)).toBe(false);
    filters.created_to = null;
    expect(isCustomLogTimeRangeValid(filters)).toBe(false);
  });
});

describe("查询参数构建", () => {
  it("normalizeLogFilterValue：空值跳过、时间转秒、其它转字符串", () => {
    expect(normalizeLogFilterValue("model", "")).toBeNull();
    expect(normalizeLogFilterValue("model", undefined)).toBeNull();
    expect(normalizeLogFilterValue("created_from", new Date(1_000_000))).toBe("1000");
    expect(normalizeLogFilterValue("model", "gpt")).toBe("gpt");
    expect(normalizeLogFilterValue("status_code", 200)).toBe("200");
  });

  it("列表参数包含页码/页大小与全部非空筛选", () => {
    const filters = createDefaultLogFilters(NOW);
    filters.model = "gpt-5";
    filters.request_status = "success";
    const params = buildLogListParams(filters, 2, 50);
    expect(params.page).toBe("2");
    expect(params.page_size).toBe("50");
    expect(params.model).toBe("gpt-5");
    expect(params.request_status).toBe("success");
    expect(params.created_from).toBe(String((NOW - 3 * 60 * 60 * 1000) / 1000));
    expect(params.request_id).toBeUndefined();
  });

  it("统计参数使用 range=custom + start/end，且不重复时间字段", () => {
    const filters = createDefaultLogFilters(NOW);
    filters.owner_username = "admin";
    const params = buildLogStatsParams(filters);
    expect(params.range).toBe("custom");
    expect(params.start).toBe(String((NOW - 3 * 60 * 60 * 1000) / 1000));
    expect(params.end).toBe(String((NOW + 3 * 60 * 60 * 1000) / 1000));
    expect(params.owner_username).toBe("admin");
    expect(params.created_from).toBeUndefined();
  });
});

describe("筛选比较 / 签名 / chip / 高级计数", () => {
  it("isSameLogFilters 忽略 Date 对象引用差异", () => {
    const a = createDefaultLogFilters(NOW);
    const b = cloneLogFilters(a);
    expect(isSameLogFilters(a, b)).toBe(true);
    b.model = "gpt";
    expect(isSameLogFilters(a, b)).toBe(false);
  });

  it("签名随筛选变化，可用于丢弃过期下拉选项", () => {
    const filters = createDefaultLogFilters(NOW);
    const before = logFilterSignature(filters);
    filters.model = "gpt";
    expect(logFilterSignature(filters)).not.toBe(before);
  });

  it("chip 只包含非空且非时间字段，并支持自定义格式化", () => {
    const filters = createDefaultLogFilters(NOW);
    filters.channel_id = "c-1";
    filters.request_status = "failed";
    const chips = buildLogFilterChips(filters, (key, value) =>
      key === "request_status" ? "失败" : String(value)
    );
    expect(chips).toEqual([
      { key: "channel_id", label: "渠道: c-1" },
      { key: "request_status", label: "状态: 失败" }
    ]);
  });

  it("高级筛选计数排除快捷标识字段，并计入自定义时间", () => {
    const filters = createDefaultLogFilters(NOW);
    filters.request_id = "req-1";
    filters.model = "gpt";
    filters.status_code = "500";
    expect(countAdvancedFilters(filters, "request_id", "default")).toBe(1);
    // 快捷字段是 model 时，request_id 不在快捷字段里，会作为高级筛选计入
    expect(countAdvancedFilters(filters, "model", "default")).toBe(2);
    expect(countAdvancedFilters(filters, "request_id", "custom")).toBe(2);
  });
});

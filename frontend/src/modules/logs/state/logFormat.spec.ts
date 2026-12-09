import { describe, expect, it } from "vitest";
import {
  buildLogSummaryCards,
  formatApiKeyName,
  formatApiKeyOptionLabel,
  formatChannelName,
  formatInboundModel,
  formatChannelOptionLabel,
  formatCompactNumber,
  formatCost,
  formatDualCurrency,
  formatInteger,
  formatLatencyValue,
  formatLogCell,
  formatRequestStatus,
  formatRequestType,
  formatStoredJson,
  formatTimeOrDash,
  formatTokenSummary,
  parseStoredJson,
  pricingPhaseTag,
  readOptionValue,
  requestStatusTagType,
  requestTypeTagType,
  resolveDisplayStatus
} from "./logFormat";

describe("请求状态 / 类型文案", () => {
  it("请求类型与状态使用中文文案，未知值原样返回", () => {
    expect(formatRequestType("main")).toBe("主请求");
    expect(formatRequestType("ocr")).toBe("OCR");
    expect(formatRequestType("attempt")).toBe("渠道尝试");
    expect(formatRequestType("diagnostic")).toBe("连接测试");
    expect(formatRequestType("custom")).toBe("custom");
    expect(formatRequestStatus("success_with_retry")).toBe("成功（重试）");
    expect(formatRequestStatus(undefined)).toBe("-");
  });

  it("标签类型与展示状态优先使用 display_request_status", () => {
    expect(requestStatusTagType("success")).toBe("success");
    expect(requestStatusTagType("failed")).toBe("danger");
    expect(requestTypeTagType("ocr")).toBe("warning");
    expect(resolveDisplayStatus({ display_request_status: "success_with_retry", request_status: "success" })).toBe(
      "success_with_retry"
    );
    expect(resolveDisplayStatus({ request_status: "failed" })).toBe("failed");
    expect(resolveDisplayStatus(null)).toBe("");
  });
});

describe("耗时 / Token / 成本 / 时间", () => {
  it("耗时按毫秒与秒显示", () => {
    expect(formatLatencyValue(999)).toBe("999 ms");
    expect(formatLatencyValue(1500)).toBe("1.50 s");
    expect(formatLatencyValue(15000)).toBe("15.0 s");
    expect(formatLatencyValue(null)).toBe("-");
    expect(formatLatencyValue("abc")).toBe("-");
  });

  it("Token 汇总沿用入/缓/出格式", () => {
    expect(formatTokenSummary({ input_tokens: 10, cached_tokens: 2, output_tokens: 3 })).toBe(
      "入 10 / 缓 2 / 出 3"
    );
    expect(formatTokenSummary(null)).toBe("入 0 / 缓 0 / 出 0");
  });

  it("成本按币种符号与 6 位小数显示", () => {
    expect(formatCost(0.1234567, "CNY")).toBe("¥0.123457 CNY");
    expect(formatCost(1, undefined)).toBe("$1.000000 USD");
  });

  it("时间格式化为本地字符串，空值回退占位符", () => {
    expect(formatTimeOrDash(0)).toBe("-");
    expect(formatTimeOrDash(null)).toBe("-");
    expect(formatTimeOrDash(1735689600)).not.toBe("-");
  });

  it("双币种、整数与紧凑数字格式化", () => {
    expect(formatInteger(1234.6)).toBe("1,235");
    expect(formatCompactNumber(3)).toBe("3");
    expect(formatCompactNumber(1.23456)).toBe("1.23");
    expect(formatDualCurrency(7.25, null, 7.25)).toBe("¥7.25/$1.00");
    expect(formatDualCurrency(7.25, 1.1, 7.25)).toBe("¥7.25/$1.10");
  });
});

describe("Key / 渠道 / 选项文案", () => {
  it("诊断日志没有 Key 时用日志类型占位", () => {
    expect(formatApiKeyName({ request_type: "diagnostic" })).toBe("连接测试");
    expect(formatApiKeyName({ api_key_name: " key-1 " })).toBe("key-1");
    expect(formatApiKeyName({ api_key_id: "abc" })).toBe("#abc");
    expect(formatApiKeyName({})).toBe("");
  });

  it("渠道名称优先，回退渠道 ID", () => {
    expect(formatChannelName({ channel_name: " 主渠道 " })).toBe("主渠道");
    expect(formatChannelName({ channel_id: "c-1" })).toBe("c-1");
    expect(formatChannelName(null)).toBe("");
  });

  it("入站模型将渠道作用域 ID 替换为渠道名，不带 ID", () => {
    const model = "ocxp-channel-edge-channel_A7/gpt-6.1-sol";
    expect(formatInboundModel({ model, channel_name: " AI福利站 " })).toBe("AI福利站/gpt-6.1-sol");
    expect(formatInboundModel({ model, channel_id: "edge-channel_A7" })).toBe("gpt-6.1-sol");
    expect(formatInboundModel({ model })).toBe("gpt-6.1-sol");
    expect(formatInboundModel({
      model: "ocxp-channel-0123456789abcdef0123456789abcdef/gpt-6.1-sol",
      channel_id: "01234567-89ab-cdef-0123-456789abcdef"
    })).toBe("gpt-6.1-sol");
    expect(formatInboundModel({ model: "gpt-6.1-sol", channel_name: "AI福利站" })).toBe("gpt-6.1-sol");
    expect(formatInboundModel({
      model: "ocxp-channel-other-id/gpt-6.1-sol",
      channel_id: "current-id",
      channel_name: "AI福利站"
    })).toBe("ocxp-channel-other-id/gpt-6.1-sol");
  });

  it("下拉选项值/文案同时兼容对象与纯值", () => {
    expect(readOptionValue({ id: 7, name: "x" })).toBe("7");
    expect(readOptionValue("c-1")).toBe("c-1");
    expect(formatChannelOptionLabel({ id: "c-1", name: "渠道" })).toBe("渠道");
    expect(formatChannelOptionLabel({ id: "c-1" })).toBe("c-1");
    expect(formatApiKeyOptionLabel({ id: "k-1" })).toBe("#k-1");
    expect(formatApiKeyOptionLabel({ id: "k-1", name: "Key A" })).toBe("Key A");
  });
});

describe("存储 JSON 解析", () => {
  it("合法 JSON 美化/解析，非法原样返回", () => {
    expect(formatStoredJson('{"a":1}')).toBe('{\n  "a": 1\n}');
    expect(formatStoredJson("not-json")).toBe("not-json");
    expect(formatStoredJson("")).toBe("");
    expect(parseStoredJson('{"a":1}')).toEqual({ a: 1 });
    expect(parseStoredJson("not-json")).toBe("not-json");
    expect(parseStoredJson(null)).toBe("");
  });

  it("计费时段标签", () => {
    expect(pricingPhaseTag({ pricing_phase: "off_peak" })).toEqual({ label: "谷", type: "success" });
    expect(pricingPhaseTag({ pricing_phase: "peak" })).toEqual({ label: "峰", type: "warning" });
    expect(pricingPhaseTag({})).toBeNull();
  });
});

describe("表格列取值与统计卡片", () => {
  it("自定义列与普通列取值", () => {
    expect(formatLogCell({ api_key_name: "k" }, { key: "api_key_id", prop: "api_key_id" })).toBe("k");
    expect(formatLogCell({ channel_name: "c" }, { key: "channel_id" })).toBe("c");
    expect(formatLogCell({ cost: 1, cost_currency: "USD" }, { key: "cost" })).toBe("$1.000000 USD");
    expect(formatLogCell({ request_id: "r" }, { key: "request_id", prop: "request_id" })).toBe("r");
  });

  it("统计卡片输出 5 张卡的标题与数值", () => {
    const cards = buildLogSummaryCards(
      {
        request_count: 10,
        success_count: 9,
        recent_1h_request_count: 3,
        total_tokens: 100,
        rpm: 2,
        tpm: 30,
        cost_cny: 7.25,
        cost_usd: 1
      },
      7.25,
      { count: 5, status: "实时更新" }
    );
    expect(cards.map((card) => card.key)).toEqual(["requests", "concurrency", "tokens", "cost", "throughput"]);
    expect(cards[0].value).toBe("10");
    expect(cards[0].meta).toContain("成功: 9");
    expect(cards[1].title).toBe("当前并发数");
    expect(cards[1].value).toBe("5");
    expect(cards[1].meta).toBe("实时更新");
    expect(cards[3].value).toBe("¥7.25/$1.00");
    expect(cards[4].title).toBe("RPM / TPM");
    expect(cards[4].metrics).toEqual([
      { key: "rpm", label: "RPM", value: "2", unit: "请求/分钟" },
      { key: "tpm", label: "TPM", value: "30", unit: "Token/分钟" },
    ]);
  });

  it("空汇总返回零统计，但未收到并发快照时显示未知", () => {
    const cards = buildLogSummaryCards(null, 7.25);
    expect(cards[0].value).toBe("0");
    expect(cards[1].value).toBe("--");
    expect(cards[1].meta).toBe("连接中");
    expect(cards[3].value).toBe("¥0.00/$0.00");
    expect(cards[4].metrics?.map((metric) => metric.value)).toEqual(["0", "0"]);
  });

  it("有效零并发与断连未知状态不能混淆", () => {
    const zero = buildLogSummaryCards(null, 7.25, { count: 0, status: "实时更新" });
    const disconnected = buildLogSummaryCards(null, 7.25, { count: null, status: "连接已断开" });
    expect(zero[1].value).toBe("0");
    expect(disconnected[1].value).toBe("--");
    expect(disconnected[1].meta).toBe("连接已断开");
  });
});

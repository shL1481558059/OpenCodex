import { describe, expect, it } from "vitest";
import {
  DEFAULT_LOG_PAGE,
  DEFAULT_LOG_PAGE_SIZE,
  isSameLogQuerySnapshot,
  isSameSharedLogQuery,
  parseLogsQuery,
  toLogsQuery
} from "./logQuery";

const NOW = Date.UTC(2026, 0, 2, 3, 4, 5); // 固定"当前时间"，避免测试依赖真实时钟

describe("parseLogsQuery", () => {
  it("空 query 使用默认值：第 1 页、20 条、默认时间窗、请求 ID 字段", () => {
    const snapshot = parseLogsQuery({}, NOW);
    expect(snapshot.page).toBe(DEFAULT_LOG_PAGE);
    expect(snapshot.pageSize).toBe(DEFAULT_LOG_PAGE_SIZE);
    expect(snapshot.timePreset).toBe("default");
    expect(snapshot.identifierField).toBe("request_id");
    expect(snapshot.filters.created_from?.getTime()).toBe(NOW - 3 * 60 * 60 * 1000);
    expect(snapshot.filters.created_to?.getTime()).toBe(NOW + 3 * 60 * 60 * 1000);
    expect(snapshot.filters.model).toBe("");
  });

  it("恢复页码、页大小、preset、快捷标识字段与高级筛选", () => {
    const snapshot = parseLogsQuery(
      {
        page: "3",
        size: "100",
        range: "24h",
        field: "conversation_key",
        model: "gpt-5",
        request_type: "main",
        status_code: "200",
        parent_request_log_id: "42",
        conversation_key: "conv-1"
      },
      NOW
    );
    expect(snapshot.page).toBe(3);
    expect(snapshot.pageSize).toBe(100);
    expect(snapshot.timePreset).toBe("24h");
    expect(snapshot.identifierField).toBe("conversation_key");
    expect(snapshot.filters.model).toBe("gpt-5");
    expect(snapshot.filters.request_type).toBe("main");
    expect(snapshot.filters.status_code).toBe("200");
    expect(snapshot.filters.parent_request_log_id).toBe("42");
    expect(snapshot.filters.conversation_key).toBe("conv-1");
    // 24h preset 以 now 为锚点
    expect(snapshot.filters.created_to?.getTime()).toBe(NOW);
    expect(snapshot.filters.created_from?.getTime()).toBe(NOW - 24 * 60 * 60 * 1000);
  });

  it("自定义时间范围使用 URL 中的 from/to", () => {
    const from = Date.UTC(2025, 11, 1, 0, 0, 0);
    const to = Date.UTC(2025, 11, 2, 0, 0, 0);
    const snapshot = parseLogsQuery(
      { range: "custom", from: String(from), to: String(to) },
      NOW
    );
    expect(snapshot.timePreset).toBe("custom");
    expect(snapshot.filters.created_from?.getTime()).toBe(from);
    expect(snapshot.filters.created_to?.getTime()).toBe(to);
  });

  it("非法值回退默认值而不是抛错", () => {
    const snapshot = parseLogsQuery(
      {
        page: "abc",
        size: "33",
        range: "yesterday",
        field: "unknown_field",
        model: "gpt"
      },
      NOW
    );
    expect(snapshot.page).toBe(1);
    expect(snapshot.pageSize).toBe(20);
    expect(snapshot.timePreset).toBe("default");
    expect(snapshot.identifierField).toBe("request_id");
    expect(snapshot.filters.model).toBe("gpt");
  });

  it("自定义范围缺失或倒挂时回退默认时间窗", () => {
    const missing = parseLogsQuery({ range: "custom" }, NOW);
    expect(missing.timePreset).toBe("default");
    const reversed = parseLogsQuery({ range: "custom", from: String(NOW), to: String(NOW - 1000) }, NOW);
    expect(reversed.timePreset).toBe("default");
  });

  it("page 允许 0/负数时回退第一页；query 数组取第一个有效值", () => {
    expect(parseLogsQuery({ page: "-2" }, NOW).page).toBe(1);
    expect(parseLogsQuery({ page: ["", "4"] }, NOW).page).toBe(4);
  });
});

describe("toLogsQuery", () => {
  it("默认视图序列化为空 query，保持链接干净", () => {
    expect(toLogsQuery(parseLogsQuery({}, NOW))).toEqual({});
  });

  it("只序列化非默认值，并省略时间字段", () => {
    const snapshot = parseLogsQuery(
      { page: "2", size: "50", range: "7d", field: "request_id", request_id: "req-1", model: "gpt" },
      NOW
    );
    const query = toLogsQuery(snapshot);
    expect(query).toEqual({
      page: "2",
      size: "50",
      range: "7d",
      request_id: "req-1",
      model: "gpt"
    });
    expect(query.created_from).toBeUndefined();
    expect(query.created_to).toBeUndefined();
  });

  it("自定义时间范围序列化 from/to 毫秒值", () => {
    const from = Date.UTC(2025, 10, 1);
    const to = Date.UTC(2025, 10, 2);
    const snapshot = parseLogsQuery({ range: "custom", from: String(from), to: String(to) }, NOW);
    expect(toLogsQuery(snapshot)).toEqual({
      range: "custom",
      from: String(from),
      to: String(to)
    });
  });

  it("parse -> to -> parse 往返保持可分享状态", () => {
    const query = {
      page: "5",
      size: "200",
      range: "custom",
      from: String(Date.UTC(2025, 5, 1)),
      to: String(Date.UTC(2025, 5, 2)),
      field: "conversation_turn_id",
      conversation_turn_id: "turn-9",
      owner_username: "admin",
      path: "/v1/chat/completions",
      request_status: "success"
    };
    const first = parseLogsQuery(query, NOW);
    const serialized = toLogsQuery(first);
    const second = parseLogsQuery(serialized, NOW);
    expect(isSameLogQuerySnapshot(first, second)).toBe(true);
    expect(serialized).toEqual(query);
  });
});

describe("isSameSharedLogQuery", () => {
  it("忽略非 custom preset 的派生时间范围差异", () => {
    const a = parseLogsQuery({ range: "1h", model: "gpt" }, NOW);
    const b = parseLogsQuery({ range: "1h", model: "gpt" }, NOW + 60_000);
    expect(isSameLogQuerySnapshot(a, b)).toBe(false);
    expect(isSameSharedLogQuery(a, b)).toBe(true);
  });

  it("custom 时间范围必须一致", () => {
    const query = { range: "custom", from: String(NOW - 5000), to: String(NOW) };
    const a = parseLogsQuery(query, NOW);
    const b = parseLogsQuery({ ...query, from: String(NOW - 6000) }, NOW);
    expect(isSameSharedLogQuery(a, b)).toBe(false);
  });

  it("页码、页大小、筛选值变化视为不同状态", () => {
    const base = parseLogsQuery({}, NOW);
    expect(isSameSharedLogQuery(base, parseLogsQuery({ page: "2" }, NOW))).toBe(false);
    expect(isSameSharedLogQuery(base, parseLogsQuery({ size: "50" }, NOW))).toBe(false);
    expect(isSameSharedLogQuery(base, parseLogsQuery({ model: "gpt" }, NOW))).toBe(false);
  });
});

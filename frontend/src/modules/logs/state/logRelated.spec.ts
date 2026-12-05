import { describe, expect, it } from "vitest";
import { buildRelatedLogFilters } from "./logRelated";
import { createDefaultLogFilters } from "./logFilters";

const NOW = Date.UTC(2026, 0, 2, 3, 4, 5);

describe("buildRelatedLogFilters", () => {
  it("主请求查看 OCR/尝试子日志时按父日志 ID 过滤", () => {
    const current = createDefaultLogFilters(NOW);
    current.model = "ignored";
    const result = buildRelatedLogFilters(current, "parent-7", "req-1", "ocr");
    expect(result.filters.parent_request_log_id).toBe("parent-7");
    expect(result.filters.request_id).toBe("");
    expect(result.filters.request_type).toBe("ocr");
    expect(result.identifierField).toBe("parent_request_log_id");
    // 其它筛选被重置，时间范围沿用当前已应用范围
    expect(result.filters.model).toBe("");
    expect(result.filters.created_from?.getTime()).toBe(current.created_from?.getTime());
    expect(result.filters.created_to?.getTime()).toBe(current.created_to?.getTime());
  });

  it("子日志回到主请求时按 request_id 过滤", () => {
    const current = createDefaultLogFilters(NOW);
    const result = buildRelatedLogFilters(current, "child-3", "req-1", "main");
    expect(result.filters.request_id).toBe("req-1");
    expect(result.filters.parent_request_log_id).toBe("");
    expect(result.filters.request_type).toBe("main");
    expect(result.identifierField).toBe("request_id");
  });

  it("缺少父日志 ID 时回退 request_id", () => {
    const current = createDefaultLogFilters(NOW);
    const result = buildRelatedLogFilters(current, null, "req-2", "attempt");
    expect(result.filters.request_id).toBe("req-2");
    expect(result.identifierField).toBe("request_id");
  });
});

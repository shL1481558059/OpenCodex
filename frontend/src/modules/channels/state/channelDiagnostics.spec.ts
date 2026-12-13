import { describe, expect, it } from "vitest";
import {
  buildChannelTestRequest,
  createBulkTestRow,
  createEmptyTestResult,
  formatBulkTestResult,
  hasChannelTestDetails,
  markUnfinishedBulkRowsCancelled,
  resetBulkTestRows,
  summarizeBulkTestRows
} from "./channelDiagnostics";
import type { Channel } from "../api/channels";

function channel(id: string, models: Array<{ model: string; upstream_model?: string }> = []): Channel {
  return {
    owner_username: "alice",
    id,
    name: id,
    group_name: "",
    type: "chat",
    baseurl: "https://example.com",
    apikey: "key",
    auth_mode: "config",
    headers: {},
    timeout_seconds: 120,
    circuit_break_duration_seconds: 0,
    retry_count: 3,
    priority: 0,
    capacity: 3,
    active_requests: 0,
    compat: {},
    models: models as Channel["models"],
    enabled: true,
    health_status: "healthy"
  };
}

describe("createBulkTestRow", () => {
  it("默认选中第一个模型并保存模型候选", () => {
    const row = createBulkTestRow(
      channel("c1", [
        { model: "m1", upstream_model: "u1" },
        { model: "m2", upstream_model: "m2" }
      ]),
      0
    );
    expect(row.key).toBe("c1:0");
    expect(row.model).toBe("m1");
    expect(row.modelOptions).toEqual(["m1", "m2"]);
    expect(row.status).toBe("pending");
    expect(row.channel.type).toBe("chat");
  });

  it("无模型时模型为空", () => {
    const row = createBulkTestRow(channel("c2"), 1);
    expect(row.model).toBe("");
    expect(row.modelOptions).toEqual([]);
  });
});

describe("hasChannelTestDetails", () => {
  it("无结果或无详情时不展示", () => {
    expect(hasChannelTestDetails(null)).toBe(false);
    expect(hasChannelTestDetails(undefined)).toBe(false);
    expect(hasChannelTestDetails(createEmptyTestResult())).toBe(false);
  });

  it("原空详情对象仍属于可展示详情", () => {
    const result = createEmptyTestResult();
    result.details = {};
    expect(hasChannelTestDetails(result)).toBe(true);
  });

  it("只有原始事件也可展示，类型谓词不修改结果", () => {
    const result = createEmptyTestResult();
    const event = { event: "response.completed", data: {} };
    result.raw_events.push(event);
    expect(hasChannelTestDetails(result)).toBe(true);
    expect(result.details).toBeNull();
    expect(result.raw_events).toEqual([event]);
  });
});

describe("resetBulkTestRows", () => {
  it("缺少模型映射的行直接标记失败，其余重置为等待", () => {
    const rows = [
      createBulkTestRow(channel("c1", [{ model: "m1", upstream_model: "m1" }]), 0),
      createBulkTestRow(channel("c2"), 1)
    ];
    rows[0].status = "success";
    rows[1].status = "cancelled";

    resetBulkTestRows(rows);

    expect(rows[0].status).toBe("pending");
    expect(rows[0].result.phase).toBe("connecting");
    expect(rows[1].status).toBe("error");
    expect(rows[1].result.error).toBe("缺少模型映射");
  });
});

describe("markUnfinishedBulkRowsCancelled", () => {
  it("只把等待中/测试中的行标记为已取消", () => {
    const rows = [
      createBulkTestRow(channel("c1", [{ model: "m1", upstream_model: "m1" }]), 0),
      createBulkTestRow(channel("c2", [{ model: "m2", upstream_model: "m2" }]), 1),
      createBulkTestRow(channel("c3", [{ model: "m3", upstream_model: "m3" }]), 2)
    ];
    rows[0].status = "pending";
    rows[1].status = "running";
    rows[2].status = "success";

    markUnfinishedBulkRowsCancelled(rows);

    expect(rows.map((row) => row.status)).toEqual(["cancelled", "cancelled", "success"]);
    expect(rows[0].result.error).toBe("已取消");
  });
});

describe("summarizeBulkTestRows", () => {
  it("按状态汇总", () => {
    const rows = [
      createBulkTestRow(channel("c1", [{ model: "m1", upstream_model: "m1" }]), 0),
      createBulkTestRow(channel("c2", [{ model: "m2", upstream_model: "m2" }]), 1),
      createBulkTestRow(channel("c3", [{ model: "m3", upstream_model: "m3" }]), 2),
      createBulkTestRow(channel("c4", [{ model: "m4", upstream_model: "m4" }]), 3)
    ];
    rows[0].status = "success";
    rows[1].status = "error";
    rows[2].status = "running";

    expect(summarizeBulkTestRows(rows)).toEqual({
      total: 4,
      pending: 1,
      running: 1,
      success: 1,
      error: 1,
      cancelled: 0
    });
  });
});

describe("buildChannelTestRequest / formatBulkTestResult", () => {
  it("构建流式测试请求", () => {
    expect(buildChannelTestRequest("c1", "m1", "你好", 256)).toEqual({
      channel_id: "c1",
      model: "m1",
      input: "你好",
      max_output_tokens: 256
    });
  });

  it("不同状态的展示文案", () => {
    const row = createBulkTestRow(channel("c1", [{ model: "m1", upstream_model: "m1" }]), 0);
    expect(formatBulkTestResult(row)).toBe("等待测试");
    row.status = "cancelled";
    expect(formatBulkTestResult(row)).toBe("已取消");
  });
});

import { describe, expect, it } from "vitest";
import {
  QUEUE_VISIBLE_CHANNEL_LIMIT,
  QUEUE_VISIBLE_MODEL_LIMIT,
  hiddenQueueModels,
  normalizeQueuePayload,
  queueModelKey,
  queueModelOverflowCount,
  splitQueueChannels,
  visibleQueueModels,
} from "./queue";

const payload = {
  channels: [
    {
      channel_id: "c1",
      channel_name: "渠道一",
      processing_count: 3,
      models: [
        { model: "gpt-5", upstream_model: "gpt-5-up", processing_count: 2 },
        { model: "claude", upstream_model: "claude-up", processing_count: 1 },
        { model: "zero", upstream_model: "zero-up", processing_count: 0 },
      ],
    },
    { channel_id: "", channel_name: "无效", processing_count: 1, models: [] },
    { channel_id: "c2", channel_name: "零", processing_count: 0, models: [] },
    { channel_id: "c3", channel_name: "渠道三", processing_count: 1, models: "bad" },
  ],
};

describe("normalizeQueuePayload", () => {
  it("过滤无效渠道与处理中为 0 的模型", () => {
    const channels = normalizeQueuePayload(payload);
    expect(channels.map((channel) => channel.channel_id)).toEqual(["c1", "c3"]);
    expect(channels[0]?.models).toEqual([
      { model: "gpt-5", upstream_model: "gpt-5-up", processing_count: 2 },
      { model: "claude", upstream_model: "claude-up", processing_count: 1 },
    ]);
    expect(channels[1]?.models).toEqual([]);
  });

  it("非法载荷返回空数组", () => {
    expect(normalizeQueuePayload(null)).toEqual([]);
    expect(normalizeQueuePayload({})).toEqual([]);
    expect(normalizeQueuePayload({ channels: "bad" })).toEqual([]);
    expect(normalizeQueuePayload(undefined)).toEqual([]);
  });

  it("数字字符串被收敛为 number", () => {
    const channels = normalizeQueuePayload({
      channels: [{ channel_id: 1, channel_name: " c ", processing_count: "2", models: [] }],
    });
    expect(channels).toEqual([{ channel_id: "1", channel_name: "c", processing_count: 2, models: [] }]);
  });
});

describe("队列展示辅助", () => {
  const [channel] = normalizeQueuePayload(payload);

  it("拆分首屏与溢出渠道", () => {
    const channels = normalizeQueuePayload({
      channels: Array.from({ length: QUEUE_VISIBLE_CHANNEL_LIMIT + 2 }, (_, index) => ({
        channel_id: `c${index}`,
        channel_name: `渠道${index}`,
        processing_count: 1,
        models: [],
      })),
    });
    const { top, overflow } = splitQueueChannels(channels);
    expect(top).toHaveLength(QUEUE_VISIBLE_CHANNEL_LIMIT);
    expect(overflow).toHaveLength(2);
  });

  it("模型展示上限与溢出数量", () => {
    if (!channel) throw new Error("fixture 归一化失败");
    expect(visibleQueueModels(channel).map((model) => model.model)).toEqual(["gpt-5", "claude"].slice(0, QUEUE_VISIBLE_MODEL_LIMIT));
    expect(hiddenQueueModels({ ...channel, models: [...channel.models, { model: "x", upstream_model: "y", processing_count: 1 }] }).map((model) => model.model)).toEqual(["x"]);
    expect(queueModelOverflowCount(channel)).toBe(0);
    expect(queueModelOverflowCount({ ...channel, models: [...channel.models, { model: "x", upstream_model: "y", processing_count: 1 }] })).toBe(1);
  });

  it("queueModelKey 组合模型对", () => {
    expect(queueModelKey({ model: "gpt-5", upstream_model: "gpt-5-up", processing_count: 1 })).toBe("gpt-5\ngpt-5-up");
    expect(queueModelKey(null)).toBe("-\n-");
  });
});

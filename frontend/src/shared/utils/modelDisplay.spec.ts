import { describe, expect, it } from "vitest";
import { formatChannelScopedModel } from "./modelDisplay";

const MODEL = "ocxp-channel-0123456789abcdef0123456789abcdef/gpt-6.1-sol";
const CHANNEL_ID = "01234567-89ab-cdef-0123-456789abcdef";

describe("formatChannelScopedModel", () => {
  it("用匹配的渠道名称替换内部渠道作用域标识", () => {
    expect(
      formatChannelScopedModel({
        model: ` ${MODEL} `,
        channel_id: CHANNEL_ID,
        channel_name: " 主渠道 ",
      }),
    ).toBe("主渠道/gpt-6.1-sol");
  });

  it("渠道名称缺失时移除内部标识", () => {
    expect(formatChannelScopedModel({ model: MODEL, channel_id: CHANNEL_ID })).toBe(
      "gpt-6.1-sol",
    );
    expect(formatChannelScopedModel({ model: MODEL })).toBe("gpt-6.1-sol");
  });

  it("模型内渠道与当前渠道不一致时保留原值", () => {
    expect(
      formatChannelScopedModel({
        model: MODEL,
        channel_id: "fedcba98-7654-3210-0123-456789abcdef",
        channel_name: "主渠道",
      }),
    ).toBe(MODEL);
  });

  it("普通模型和空值保持原语义", () => {
    expect(formatChannelScopedModel({ model: "gpt-6.1-sol", channel_name: "主渠道" })).toBe(
      "gpt-6.1-sol",
    );
    expect(formatChannelScopedModel(null)).toBe("");
  });
});

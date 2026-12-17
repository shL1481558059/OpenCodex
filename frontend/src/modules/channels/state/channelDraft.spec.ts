import { describe, expect, it } from "vitest";
import {
  buildChannelFromDraft,
  buildChannelTestPayload,
  createCompatTexts,
  defaultChannel,
  supportsApplyPatchPromptCompat,
  supportsMapDeveloperToSystem,
  supportsPreserveThinkingHistory,
  toChannelDraft,
  validateChannelDraft
} from "./channelDraft";

function validDraft() {
  return {
    ...defaultChannel(2),
    name: "主渠道",
    baseurl: "https://example.com/v1",
    apikey: "sk-test"
  };
}

describe("validateChannelDraft", () => {
  it("通过时返回 null", () => {
    expect(validateChannelDraft(validDraft())).toBeNull();
  });

  it("缺少名称 / 类型 / Base URL 时给出中文提示", () => {
    expect(validateChannelDraft({ ...validDraft(), name: "  " })).toBe("请填写渠道名称");
    expect(validateChannelDraft({ ...validDraft(), type: "unknown" })).toBe("请选择有效的服务类型");
    expect(validateChannelDraft({ ...validDraft(), baseurl: "" })).toBe("请填写 Base URL");
    expect(validateChannelDraft({ ...validDraft(), baseurl: "ftp://x" })).toBe(
      "Base URL 必须以 http:// 或 https:// 开头"
    );
  });

  it("配置 Key 认证必须填写 API Key", () => {
    expect(validateChannelDraft({ ...validDraft(), apikey: "" })).toBe(
      "认证方式为“配置 Key”时必须填写 API Key"
    );
  });

  it("容量与超时必须是正整数", () => {
    expect(validateChannelDraft({ ...validDraft(), capacity: 0 })).toBe("容量必须是正整数");
    expect(validateChannelDraft({ ...validDraft(), timeout_seconds: 0 })).toBe("超时秒数必须是正整数");
  });
});

describe("buildChannelFromDraft", () => {
  it("生成保存请求体并裁剪空白", () => {
    const payload = buildChannelFromDraft(
      { ...validDraft(), name: " 主渠道 ", group_name: " 生产 " },
      createCompatTexts({}),
      '{"X-Test":"1"}'
    );

    expect(payload.name).toBe("主渠道");
    expect(payload.group_name).toBe("生产");
    expect(payload.headers).toEqual({ "X-Test": "1" });
    expect(payload.priority).toBe(2);
    expect(payload.capacity).toBe(3);
    expect(payload.enabled).toBe(true);
  });

  it("空 id 时用名称生成 slug-id", () => {
    const payload = buildChannelFromDraft(validDraft(), createCompatTexts({}), "{}");
    expect(payload.id).toMatch(/^[a-z0-9-]+-[a-z0-9]{6}$/);
  });

  it("图片渠道强制 retry_count=0 并写入方言", () => {
    const payload = buildChannelFromDraft(
      { ...validDraft(), type: "images", retry_count: 5 },
      createCompatTexts({ images_api_dialect: "xai" }),
      "{}"
    );
    expect(payload.retry_count).toBe(0);
    expect(payload.compat?.images_api_dialect).toBe("xai");
  });

  it("请求头不是 JSON 对象时抛错", () => {
    expect(() => buildChannelFromDraft(validDraft(), createCompatTexts({}), "[]")).toThrow(
      "请求头必须是 JSON 对象"
    );
  });

  it("请求头 JSON 非法时抛错", () => {
    expect(() => buildChannelFromDraft(validDraft(), createCompatTexts({}), "{bad")).toThrow(
      "请求头 不是合法 JSON"
    );
  });
});

describe("createCompatTexts / buildChannelFromDraft 兼容字段", () => {
  it("map / list 文本与 JSON 互转", () => {
    const texts = createCompatTexts({
      rename_params: { from: "to" },
      drop_params: ["a", "b"],
      force_params: { temperature: 0.2 },
      default_params: { name: { type: "text" } },
      multi_agent_v2_mode: "v2"
    });

    expect(texts.rename_params).toBe("from=to");
    expect(texts.drop_params).toBe("a\nb");
    expect(texts.force_params).toBe('temperature=0.2');
    expect(texts.default_params).toBe('name={"type":"text"}');
    expect(texts.multi_agent_v2_mode).toBe("v2");
  });

  it("自动策略与空字段不会写入 compat", () => {
    const payload = buildChannelFromDraft(
      { ...validDraft(), type: "chat" },
      createCompatTexts({ multi_agent_v2_mode: "auto", rename_params: {} }),
      "{}"
    );
    expect(payload.compat).not.toHaveProperty("multi_agent_v2_mode");
    expect(payload.compat).not.toHaveProperty("rename_params");
  });

  it("developer 角色回退默认关闭，且仅由 chat 渠道保存", () => {
    const defaults = createCompatTexts();
    expect(defaults.map_developer_to_system).toBe(false);
    expect(supportsMapDeveloperToSystem("chat")).toBe(true);
    expect(supportsMapDeveloperToSystem("responses")).toBe(false);

    const chatPayload = buildChannelFromDraft(validDraft(), defaults, "{}");
    expect(chatPayload.compat?.map_developer_to_system).toBe(false);

    const enabledPayload = buildChannelFromDraft(
      validDraft(),
      { ...defaults, map_developer_to_system: true },
      "{}"
    );
    expect(enabledPayload.compat?.map_developer_to_system).toBe(true);

    const responsesPayload = buildChannelFromDraft(
      { ...validDraft(), type: "responses" },
      { ...defaults, map_developer_to_system: true },
      "{}"
    );
    expect(responsesPayload.compat).not.toHaveProperty("map_developer_to_system");

    const imagesPayload = buildChannelFromDraft(
      { ...validDraft(), type: "images" },
      { ...defaults, map_developer_to_system: true },
      "{}"
    );
    expect(imagesPayload.compat).not.toHaveProperty("map_developer_to_system");
  });
});

describe("toChannelDraft / buildChannelTestPayload", () => {
  it("原默认草稿可直接作为输入，默认值和优先级不变", () => {
    const source = defaultChannel(7);
    expect(toChannelDraft(source)).toEqual(source);
  });

  it("服务端渠道转草稿并保底默认值", () => {
    const draft = toChannelDraft({
      id: "c1",
      name: "渠道",
      type: "chat",
      baseurl: "https://example.com",
      priority: 3,
      capacity: 4,
      models: [{ model: "m1", upstream_model: "u1" }]
    });
    expect(draft.id).toBe("c1");
    expect(draft.priority).toBe(3);
    expect(draft.capacity).toBe(4);
    expect(draft.models).toEqual([{ model: "m1", upstream_model: "u1" }]);
    expect(draft.enabled).toBe(true);
    expect(draft.timeout_seconds).toBe(120);
  });

  it("发现模型请求携带渠道草稿与固定测试参数", () => {
    const payload = buildChannelTestPayload(buildChannelFromDraft(validDraft(), createCompatTexts({}), "{}"));
    expect(payload.model).toBe("");
    expect(payload.input).toBe("你好");
    expect(payload.max_output_tokens).toBe(256);
    expect(payload.enabled).toBe(true);
  });

  it("chat/messages 支持提示词兼容与思考历史", () => {
    expect(supportsApplyPatchPromptCompat("chat")).toBe(true);
    expect(supportsApplyPatchPromptCompat("responses")).toBe(false);
    expect(supportsPreserveThinkingHistory("messages")).toBe(true);
    expect(supportsPreserveThinkingHistory("images")).toBe(false);
  });
});

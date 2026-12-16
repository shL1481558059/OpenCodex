import { describe, expect, it } from "vitest";
import type { ModelInfo } from "../api/modelCatalog";
import { createEditorDraft } from "./modelEditorDraft";

function model(capabilities: Record<string, unknown>, catalog: Record<string, unknown> = {}): ModelInfo {
  return {
    id: "model", provider_code: "openai", provider_name: "OpenAI", model_key: "model",
    display_name: "Model", match_type: "exact", match_pattern: "model", match_patterns: ["model"],
    capabilities, catalog, enabled: true, pricing: null,
  };
}

describe("modelEditorDraft 已归一化的能力字段", () => {
  it("默认工厂保留原布尔/窗口值，不增加运行时字段", () => {
    const draft = createEditorDraft();
    expect(draft.capabilities).toEqual({ supports_image: false, context_window: 128000 });
    expect(draft.id).toBeNull();
  });

  it.each([[true, true], ["true", false], [1, false]] as const)("图片能力 %s 仍仅严格 true 开启", (value, expected) => {
    expect(createEditorDraft(model({ supports_image: value })).capabilities.supports_image).toBe(expected);
  });

  it("Catalog 窗口优先并按原 Number 转换，能力扩展深复制", () => {
    const source = model({ context_window: "10", extension: { keys: ["value"] } }, { context_window: "20" });
    const draft = createEditorDraft(source);
    expect(draft.capabilities.context_window).toBe(20);
    expect(draft.context_window_baseline).toBe(20);
    expect(draft.capabilities.extension).toEqual({ keys: ["value"] });
    expect(draft.capabilities.extension).not.toBe(source.capabilities.extension);
  });

  it("零 Catalog 窗口沿原真值回落，坏字符串仍得到 NaN，不新增修复", () => {
    expect(createEditorDraft(model({ context_window: "10" }, { context_window: 0 })).capabilities.context_window).toBe(10);
    expect(createEditorDraft(model({}, { context_window: "invalid" })).capabilities.context_window).toBeNaN();
  });
});

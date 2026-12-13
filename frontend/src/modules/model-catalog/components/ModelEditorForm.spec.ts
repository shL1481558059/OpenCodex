import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElButton, ElForm, ElFormItem, ElInput, ElRadioButton, ElSelect, ElTable } from "element-plus";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { createEditorDraft } from "../state/modelEditorDraft";
import ModelEditorForm from "./ModelEditorForm.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => {
  mounted.splice(0).forEach(wrapper => wrapper.unmount());
  vi.restoreAllMocks();
});

async function render(overrides = {}) {
  const draft = reactive(createEditorDraft());
  const wrapper = mount(ModelEditorForm, {
    attachTo: document.body,
    props: { draft, providers: [{ code: "openai", name: "OpenAI" }], ...overrides },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, draft };
}

describe("ModelEditorForm 冻结的共享契约", () => {
  it("默认值和同一草稿保持，输入直接编辑原对象", async () => {
    const { wrapper, draft } = await render({ providers: undefined });
    expect(wrapper.props("draft")).toBe(draft);
    expect(wrapper.findComponent(ElForm).props("model")).toBe(draft);
    expect(wrapper.props("providers")).toEqual([]);
    expect(wrapper.props("channel")).toBe(false);
    expect(wrapper.props("isMobile")).toBe(false);
    expect(wrapper.props("catalogText")).toBe("{}");
    const key = wrapper.findAllComponents(ElFormItem).find(item => item.props("label") === "模型标识")!;
    await key.find("input").setValue("edited-model");
    expect(draft.model_key).toBe("edited-model");
  });

  it("清空数字输入仍按原组件写入 null，不添加默认修复", async () => {
    const { wrapper, draft } = await render({ isMobile: true });
    const context = wrapper.findAllComponents(ElFormItem).find(item => item.props("label") === "上下文窗口")!.find("input");
    await context.setValue("");
    await context.trigger("blur");
    expect(draft.capabilities.context_window).toBeNull();
    draft.pricing.time_zone = "UTC";
    draft.pricing.off_peak_windows = [{ start: "00:00", end: "01:00", days: [] }];
    draft.pricing.rules[0].off_peak_enabled = true;
    draft.pricing.rules[0].billing_mode = "tiered_tokens";
    draft.pricing.rules[0].tiers = [{ up_to: 100, unit_price: 2 }];
    await flushPromises();
    const rule = wrapper.find(".rule-item");
    const fields = wrapper.findAllComponents(ElFormItem).filter(item => item.element.closest(".rule-item") === rule.element);
    for (const label of ["单价", "谷段单价"]) {
      const input = fields.find(item => item.props("label") === label)!.find("input");
      await input.setValue("");
      await input.trigger("blur");
    }
    const tier = rule.find('input[aria-label="窗口档单价"]');
    await tier.setValue("");
    await tier.trigger("blur");
    expect(draft.pricing.rules[0].unit_price).toBeNull();
    expect(draft.pricing.rules[0].off_peak_unit_price).toBeNull();
    expect(draft.pricing.rules[0].tiers[0].unit_price).toBeNull();
  });

  it("渠道只读关系与 Agent 继承选项保持，切换不重置草稿", async () => {
    const { wrapper, draft } = await render();
    expect(wrapper.findAllComponents(ElRadioButton).map(button => button.props("value"))).toEqual(["enabled", "disabled"]);
    draft.request_model = "request";
    draft.upstream_model = "upstream";
    await wrapper.setProps({ channel: true });
    expect(wrapper.findAllComponents(ElRadioButton).map(button => button.props("value"))).toEqual(["inherit", "enabled", "disabled"]);
    for (const label of ["请求模型", "上游模型"]) {
      const input = wrapper.findAllComponents(ElFormItem).find(item => item.props("label") === label)!.findComponent(ElInput);
      expect(input.props("disabled")).toBe(true);
    }
    expect(draft.request_model).toBe("request");
    expect(draft.agent_simulation).toBe("disabled");
  });

  it("桌面和移动借用同一计价规则，模式切换不复制数组", async () => {
    const { wrapper, draft } = await render();
    const rules = draft.pricing.rules;
    expect(wrapper.findComponent(ElTable).props("data")).toBe(rules);
    await wrapper.setProps({ isMobile: true });
    expect(wrapper.findComponent(ElTable).exists()).toBe(false);
    expect(wrapper.findAll(".rule-item")).toHaveLength(rules.length);
    expect(draft.pricing.rules).toBe(rules);
    await wrapper.setProps({ isMobile: false });
    expect(wrapper.findComponent(ElTable).props("data")).toBe(rules);
  });

  it("匹配类型仍调用原转换，保留首键与原精确数组语法", async () => {
    const { wrapper, draft } = await render();
    draft.match_patterns = ["first", "second"];
    const select = wrapper.findAllComponents(ElFormItem).find(item => item.props("label") === "匹配类型")!.findComponent(ElSelect);
    select.vm.$emit("update:modelValue", "prefix");
    select.vm.$emit("change", "prefix");
    await flushPromises();
    expect(draft.match_pattern).toBe("first");
    expect(draft.match_patterns).toEqual([]);
    select.vm.$emit("update:modelValue", "exact");
    select.vm.$emit("change", "exact");
    await flushPromises();
    expect(draft.match_patterns).toEqual(["first"]);
  });

  it("Catalog 只发出原字符串模型更新，不在展示层解析", async () => {
    const { wrapper } = await render();
    await wrapper.find(".el-collapse-item__header").trigger("click");
    await wrapper.find(".advanced-collapse textarea").setValue("not json");
    expect(wrapper.emitted("update:catalogText")).toEqual([["not json"]]);
  });

  it("峰谷窗口添加/删除直接修改原数组，保留跨午夜提示", async () => {
    const { wrapper, draft } = await render();
    const windows = draft.pricing.off_peak_windows;
    await wrapper.findAllComponents(ElButton).find(button => button.text() === "添加谷段窗口")!.trigger("click");
    expect(windows).toHaveLength(1);
    expect(draft.pricing.off_peak_windows).toBe(windows);
    expect(wrapper.text()).toContain("保存后按起始日拆成两段");
    await wrapper.find('button[aria-label="删除谷段窗口"]').trigger("click");
    expect(windows).toHaveLength(0);
  });

  it("折扣仍保留原 UI 警告/成功提示和填充值", async () => {
    const warning = vi.spyOn(ElMessage, "warning").mockReturnValue({ close: vi.fn() });
    const success = vi.spyOn(ElMessage, "success").mockReturnValue({ close: vi.fn() });
    const { wrapper, draft } = await render();
    const fill = wrapper.findAllComponents(ElButton).find(button => button.text() === "按折扣填充谷价")!;
    await fill.trigger("click");
    expect(warning).toHaveBeenCalledWith("先为需要打折的计费项打开峰谷开关");
    draft.pricing.rules[0].unit_price = 2;
    draft.pricing.rules[0].off_peak_enabled = true;
    await fill.trigger("click");
    expect(draft.pricing.rules[0].off_peak_unit_price).toBe(1);
    expect(success).toHaveBeenCalledWith("已按峰价的 0.5 倍填充 1 项谷价");
  });

  it("原 30 秒时钟在挂载创建并在卸载释放，不新增关闭策略", async () => {
    const interval = vi.spyOn(globalThis, "setInterval");
    const clear = vi.spyOn(globalThis, "clearInterval");
    const { wrapper } = await render();
    const index = interval.mock.calls.findIndex(call => call[1] === 30000);
    expect(index).toBeGreaterThanOrEqual(0);
    const id = interval.mock.results[index].value;
    const callback = interval.mock.calls[index][0] as () => void;
    const now = vi.spyOn(Date, "now").mockReturnValue(123456);
    callback();
    expect(now).toHaveBeenCalled();
    wrapper.unmount();
    mounted.splice(mounted.indexOf(wrapper), 1);
    expect(clear).toHaveBeenCalledWith(id);
  });
});

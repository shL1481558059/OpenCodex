import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElAutocomplete, ElButton, ElSelect, ElTag } from "element-plus";
import type { AutocompleteProps } from "element-plus";
import { createDefaultFilterOptions } from "../composables/useLogFilterOptions";
import { createDefaultLogFilters } from "../state/logFilters";
import LogFilterPanel from "./LogFilterPanel.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const draft = reactive(createDefaultLogFilters());
  const options = createDefaultFilterOptions();
  options.channel_ids = [{ id: "channel", name: "主渠道" }];
  const identifierSuggestions = vi.fn();
  const modelSuggestions = vi.fn();
  const loadOptions = vi.fn(async () => []);
  const filterVisible = vi.fn();
  const wrapper = mount(LogFilterPanel, {
    attachTo: document.body,
    props: {
      timePreset: "default", identifierField: "request_id", identifierValue: "",
      draft, options, optionLoading: { channel_id: false }, loading: false, dirty: false,
      chips: [], appliedAdvancedCount: 0, identifierSuggestions, modelSuggestions, loadOptions, filterVisible,
      ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, draft, options, identifierSuggestions, modelSuggestions, loadOptions, filterVisible };
}

describe("LogFilterPanel", () => {
  it("绑定原草稿和选项，模型/状态/渠道输入不创建第二份对象", async () => {
    const { wrapper, draft, options } = await render();
    expect(wrapper.props("draft")).toBe(draft);
    expect(wrapper.props("options")).toBe(options);
    await wrapper.findAllComponents(ElAutocomplete)[1].find("input").setValue("new-model");
    wrapper.findAllComponents(ElSelect)[2].vm.$emit("update:modelValue", "success");
    wrapper.findAllComponents(ElSelect)[3].vm.$emit("update:modelValue", "channel");
    await flushPromises();
    expect(draft.model).toBe("new-model");
    expect(draft.request_status).toBe("success");
    expect(draft.channel_id).toBe("channel");
  });

  it("三项 model 和选择 change 保留原值与命令，不自行查询", async () => {
    const { wrapper } = await render();
    const selects = wrapper.findAllComponents(ElSelect);
    selects[0].vm.$emit("update:modelValue", "custom");
    selects[0].vm.$emit("change", "custom");
    selects[1].vm.$emit("update:modelValue", "conversation_key");
    selects[1].vm.$emit("change", "conversation_key");
    await wrapper.findAllComponents(ElAutocomplete)[0].find("input").setValue("conversation");
    expect(wrapper.emitted("update:timePreset")).toEqual([["custom"]]);
    expect(wrapper.emitted("time-change")).toEqual([["custom"]]);
    expect(wrapper.emitted("update:identifierField")).toEqual([["conversation_key"]]);
    expect(wrapper.emitted("identifier-change")).toEqual([["conversation_key"]]);
    expect(wrapper.emitted("update:identifierValue")).toEqual([["conversation"]]);
    expect(wrapper.emitted("submit")).toBeUndefined();
  });

  it("自动补全仍借用原函数和 300ms/非聚焦触发设置，Enter 只提交一次", async () => {
    const { wrapper, identifierSuggestions, modelSuggestions } = await render();
    const inputs = wrapper.findAllComponents(ElAutocomplete);
    const settings = inputs.map(input => input.props() as AutocompleteProps);
    expect(settings[0].fetchSuggestions).toBe(identifierSuggestions);
    expect(settings[1].fetchSuggestions).toBe(modelSuggestions);
    expect(settings.every(input => input.debounce === 300 && input.triggerOnFocus === false)).toBe(true);
    await inputs[1].find("input").trigger("keyup", { key: "Enter" });
    expect(wrapper.emitted("submit")).toEqual([[1]]);
  });

  it("渠道远程和显隐回调保留固定 field 与原参数", async () => {
    const { wrapper, loadOptions, filterVisible } = await render();
    const channel = wrapper.findAllComponents(ElSelect)[3];
    await channel.props("remoteMethod")!(" needle ");
    channel.vm.$emit("visible-change", true);
    expect(loadOptions).toHaveBeenCalledWith("channel_id", " needle ");
    expect(filterVisible).toHaveBeenCalledWith("channel_id", true);
  });

  it("表单提交、重置和高级按钮只发命令，保留 loading 与计数", async () => {
    const { wrapper } = await render({ loading: true, appliedAdvancedCount: 2 });
    expect(wrapper.findAllComponents(ElButton)[0].props("loading")).toBe(true);
    await wrapper.find("form").trigger("submit");
    const buttons = wrapper.findAllComponents(ElButton);
    await buttons.find(button => button.text() === "重置")!.trigger("click");
    await buttons.find(button => button.text().startsWith("更多筛选"))!.trigger("click");
    expect(wrapper.emitted("submit")).toEqual([[1]]);
    expect(wrapper.emitted("reset")).toEqual([[]]);
    expect(wrapper.emitted("advanced")).toEqual([[]]);
    expect(wrapper.text()).toContain("2");
  });

  it("已应用 chip 与未提交提示分开，关闭保留原 key", async () => {
    const { wrapper } = await render();
    expect(wrapper.find(".log-active-filters").exists()).toBe(false);
    await wrapper.setProps({ dirty: true, chips: [{ key: "model", label: "模型: saved" }] });
    expect(wrapper.find(".log-active-filters").attributes("aria-live")).toBe("polite");
    expect(wrapper.text()).toContain("有未应用更改");
    wrapper.findComponent(ElTag).vm.$emit("close");
    expect(wrapper.emitted("clear-chip")).toEqual([["model"]]);
  });
});

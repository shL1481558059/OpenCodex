import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElAutocomplete, ElButton, ElDatePicker, ElDrawer, ElFormItem, ElOption, ElSelect } from "element-plus";
import type { AutocompleteProps } from "element-plus";
import { createDefaultFilterOptions, type SuggestionCallback } from "../composables/useLogFilterOptions";
import { createDefaultLogFilters } from "../state/logFilters";
import LogAdvancedFilterDrawer from "./LogAdvancedFilterDrawer.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const draft = reactive(createDefaultLogFilters());
  const options = createDefaultFilterOptions();
  options.status_codes = [200];
  options.api_key_ids = [{ id: "key", name: "调用密钥" }];
  const loadOptions = vi.fn(async () => []);
  const filterVisible = vi.fn();
  const loadSuggestions = vi.fn(async (_field: string, _query: string, callback: SuggestionCallback) => { callback([]); });
  const wrapper = mount(LogAdvancedFilterDrawer, {
    attachTo: document.body,
    props: {
      modelValue: true, draft, options, optionLoading: {}, timePreset: "default",
      identifierField: "request_id", canManage: true, dirty: false, loading: false,
      selectedCount: 0, loadOptions, filterVisible, loadSuggestions, ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, draft, options, loadOptions, filterVisible, loadSuggestions };
}

describe("LogAdvancedFilterDrawer", () => {
  it("保持尺寸、方向与原草稿，只有 custom 展示日期且输入写回同一字段", async () => {
    const { wrapper, draft } = await render();
    expect(wrapper.findComponent(ElDrawer).props("size")).toBe("min(520px, 100vw)");
    expect(wrapper.findComponent(ElDrawer).props("direction")).toBe("rtl");
    expect(wrapper.props("draft")).toBe(draft);
    expect(wrapper.findAllComponents(ElDatePicker)).toHaveLength(0);
    await wrapper.setProps({ timePreset: "custom" });
    const dates = wrapper.findAllComponents(ElDatePicker);
    expect(dates).toHaveLength(2);
    expect(dates.every(date => date.props("type") === "datetime" && date.props("clearable") === false)).toBe(true);
    const start = new Date("2030-01-01T10:00:00Z");
    dates[0].vm.$emit("update:modelValue", start);
    expect(draft.created_from).toBe(start);
  });

  it.each([
    ["request_id", "请求 ID"], ["conversation_key", "会话键"],
    ["conversation_turn_id", "Turn ID"], ["conversation_window_id", "窗口 ID"],
    ["previous_response_id", "上一响应 ID"],
  ] as const)("快捷字段 %s 不重复展示，其他关联字段保留顺序", async (identifierField, label) => {
    const { wrapper } = await render({ identifierField });
    const labels = wrapper.findAllComponents(ElFormItem).map(item => item.props("label"));
    expect(labels).not.toContain(label);
    expect(wrapper.findAllComponents(ElAutocomplete)).toHaveLength(4);
  });

  it("父日志快捷字段保留全部关联输入，自动补全传入原 field/query/callback", async () => {
    const { wrapper, draft, loadSuggestions } = await render({ identifierField: "parent_request_log_id" });
    const inputs = wrapper.findAllComponents(ElAutocomplete);
    expect(inputs).toHaveLength(5);
    await inputs[0].find("input").setValue("request");
    expect(draft.request_id).toBe("request");
    const callback = vi.fn();
    const fetch = (inputs[0].props() as AutocompleteProps).fetchSuggestions as (query: string, callback: SuggestionCallback) => Promise<void>;
    await fetch("needle", callback);
    expect(loadSuggestions).toHaveBeenCalledWith("request_id", "needle", callback);
    expect(inputs.every(input => {
      const settings = input.props() as AutocompleteProps;
      return settings.debounce === 300 && settings.triggerOnFocus === false;
    })).toBe(true);
    await inputs[0].find("input").trigger("keyup", { key: "Enter" });
    expect(wrapper.emitted("apply")).toEqual([[]]);
  });

  it("远程字段和显示回调不换参数，状态码仍用字符串，权限控制用户字段", async () => {
    const { wrapper, loadOptions, filterVisible } = await render();
    const fields = ["path", "request_type", "status_code", "owner_username", "api_key_id"];
    const selects = wrapper.findAllComponents(ElSelect);
    for (let index = 0; index < fields.length; index += 1) {
      selects[index].vm.$emit("visible-change", true);
      expect(filterVisible).toHaveBeenCalledWith(fields[index], true);
      if (fields[index] !== "request_type") {
        await selects[index].props("remoteMethod")!(" raw ");
        expect(loadOptions).toHaveBeenCalledWith(fields[index], " raw ");
      }
    }
    expect(wrapper.findAllComponents(ElOption).find(option => option.props("label") === 200)!.props("value")).toBe("200");
    await wrapper.setProps({ canManage: false });
    expect(wrapper.findAllComponents(ElFormItem).map(item => item.props("label"))).not.toContain("用户");
    expect(wrapper.text()).toContain("未选择时默认不含渠道尝试日志");
  });

  it("dirty/计数/loading 只展示，应用和清空不自行关闭", async () => {
    const { wrapper } = await render({ dirty: true, selectedCount: 3 });
    expect(wrapper.text()).toContain("条件修改后点击“应用筛选”才会刷新列表");
    expect(wrapper.text()).toContain("已选 3 项");
    const buttons = wrapper.findAllComponents(ElButton);
    await buttons.find(button => button.text() === "清空高级")!.trigger("click");
    await buttons.find(button => button.text() === "应用筛选")!.trigger("click");
    expect(wrapper.emitted("clear")).toEqual([[]]);
    expect(wrapper.emitted("apply")).toEqual([[]]);
    expect(wrapper.emitted("update:modelValue")).toBeUndefined();
    await wrapper.setProps({ loading: true });
    expect(wrapper.findAllComponents(ElButton).find(button => button.text() === "应用筛选")!.props("loading")).toBe(true);
  });
});

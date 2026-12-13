import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElButton, ElDropdown, ElInput, ElSelect } from "element-plus";
import type { ModelCatalogFilters } from "../state/modelCatalogQuery";
import ModelCatalogToolbar from "./ModelCatalogToolbar.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const filters = reactive<ModelCatalogFilters>({ query: "", enabled: null });
  const fileInputRef = vi.fn();
  const wrapper = mount(ModelCatalogToolbar, {
    attachTo: document.body,
    props: {
      filters, selectedCount: 0, batchAction: "", catalogExporting: false, catalogImporting: false,
      catalogSyncing: false, providersLoading: false, fileInputRef, ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, filters, fileInputRef };
}

describe("ModelCatalogToolbar", () => {
  it("借用原筛选对象，输入/Enter/clear/状态变化保留命令", async () => {
    const { wrapper, filters } = await render();
    expect(wrapper.props("filters")).toBe(filters);
    const input = wrapper.findComponent(ElInput);
    await input.find("input").setValue("model");
    expect(filters.query).toBe("model");
    await input.find("input").trigger("keyup", { key: "Enter" });
    input.vm.$emit("clear");
    const select = wrapper.findComponent(ElSelect);
    select.vm.$emit("update:modelValue", false);
    select.vm.$emit("change", false);
    expect(filters.enabled).toBe(false);
    expect(wrapper.emitted("load")).toEqual([[], [], []]);
  });

  it("批量条件/计数/loading 保持，不自行操作选择或 API", async () => {
    const { wrapper } = await render();
    expect(wrapper.text()).not.toContain("批量启用");
    await wrapper.setProps({ selectedCount: 2, batchAction: "delete", catalogExporting: true, catalogSyncing: true, providersLoading: true });
    const buttons = wrapper.findAllComponents(ElButton);
    expect(buttons.find(button => button.text().startsWith("批量删除"))!.props("loading")).toBe(true);
    expect(buttons.find(button => button.text().startsWith("批量启用"))!.props("loading")).toBe(false);
    expect(buttons.find(button => button.text() === "导出")!.props("loading")).toBe(true);
    expect(buttons.find(button => button.text() === "导入")!.props("loading")).toBe(true);
    expect(buttons.find(button => button.text() === "新增模型")!.props("loading")).toBe(true);
    expect(wrapper.text()).toContain("批量启用 (2)");
  });

  it("原按钮命令与新增供应商 false 参数原样传出", async () => {
    const { wrapper } = await render({ selectedCount: 1 });
    const commands = [
      ["搜索", "load"], ["刷新", "refresh"], ["导出", "export"], ["新增模型", "create-model"],
      ["清空", "clear-selection"], ["批量启用 (1)", "batch-enable"],
      ["批量停用 (1)", "batch-disable"], ["批量删除 (1)", "batch-delete"],
    ];
    for (const [label, event] of commands) {
      await wrapper.findAllComponents(ElButton).find(button => button.text() === label)!.trigger("click");
      expect(wrapper.emitted(event)).toEqual([[]]);
    }
    await wrapper.findAllComponents(ElButton).find(button => button.text() === "新增供应商")!.trigger("click");
    expect(wrapper.emitted("create-provider")).toEqual([[false]]);
  });

  it("导入 dropdown 保留原 command，包括未知字符串不做转换", async () => {
    const { wrapper } = await render();
    const dropdown = wrapper.findComponent(ElDropdown);
    for (const command of ["file", "sync", "future"]) dropdown.vm.$emit("command", command);
    expect(wrapper.emitted("import-command")).toEqual([["file"], ["sync"], ["future"]]);
  });

  it("原生 input ref 挂载/卸载和 change 原目标交回页面", async () => {
    const { wrapper, fileInputRef } = await render();
    const input = wrapper.find('input[type="file"]');
    expect(input.attributes("accept")).toBe("application/json,.json");
    expect(input.classes()).toContain("catalog-file-input");
    expect(fileInputRef.mock.calls.some(call => call[0] === input.element)).toBe(true);
    await input.trigger("change");
    const event = wrapper.emitted("file-change")![0][0] as Event;
    expect(event.target).toBe(input.element);
    await wrapper.setProps({ selectedCount: 1 });
    expect(fileInputRef.mock.calls.filter(call => call[0] !== null).every(call => call[0] === input.element)).toBe(true);
    wrapper.unmount();
    mounted.splice(mounted.indexOf(wrapper), 1);
    expect(fileInputRef.mock.calls.at(-1)?.[0]).toBeNull();
  });
});

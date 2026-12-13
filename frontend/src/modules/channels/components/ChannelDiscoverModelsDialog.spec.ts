import { afterEach, describe, expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ElementPlus, { ElButton, ElCheckbox, ElDialog, ElTable, ElTableColumn } from "element-plus";
import type { TableInstance } from "element-plus";
import type { DiscoveredModelRow } from "../composables/useChannelModelDiscovery";
import ChannelDiscoverModelsDialog from "./ChannelDiscoverModelsDialog.vue";

const rows: DiscoveredModelRow[] = [{ model: "mapped", exists: true }, { model: "new", exists: false }];
const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const wrapper = mount(ChannelDiscoverModelsDialog, {
    attachTo: document.body,
    props: {
      modelValue: true, rows, isMobile: false, selectedCount: 0, isSelected: () => false, ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return wrapper;
}

describe("ChannelDiscoverModelsDialog", () => {
  it("桌面暴露原表格选择接口与行事件，已有模型不可选", async () => {
    const wrapper = await render();
    const table = (wrapper.vm as unknown as { tableRef: TableInstance }).tableRef;
    expect(wrapper.findComponent(ElTable).props("rowKey")).toBe("model");
    const selectable = wrapper.findAllComponents(ElTableColumn)[0].props("selectable")!;
    expect(selectable(rows[0], 0)).toBe(false);
    expect(selectable(rows[1], 1)).toBe(true);
    table.toggleRowSelection(rows[1], true);
    await flushPromises();
    expect(wrapper.emitted("selection-change")?.at(-1)).toEqual([[rows[1]]]);
    table.clearSelection();
    await flushPromises();
    expect(wrapper.emitted("selection-change")?.at(-1)).toEqual([[]]);
  });

  it("移动布局没有桌面引用，保留同一模型状态与尺寸", async () => {
    const wrapper = await render();
    expect(wrapper.findComponent(ElDialog).props("width")).toBe("720px");
    await wrapper.setProps({ isMobile: true });
    expect((wrapper.vm as unknown as { tableRef: TableInstance | null }).tableRef).toBeNull();
    expect(wrapper.findComponent(ElDialog).props("fullscreen")).toBe(true);
    expect(wrapper.text()).toContain("已存在");
    expect(wrapper.text()).toContain("可添加");
  });

  it("移动选择读取父状态并发出原行与值，已有行禁用", async () => {
    const wrapper = await render({ isMobile: true, selectedCount: 1, isSelected: (model: string) => model === "new" });
    const checkboxes = wrapper.findAllComponents(ElCheckbox);
    expect(checkboxes[0].props("disabled")).toBe(true);
    expect(checkboxes[1].props("modelValue")).toBe(true);
    await checkboxes[1].find("input").setValue(false);
    expect(wrapper.emitted("select-model")).toEqual([[rows[1], false]]);
    expect(rows[1].exists).toBe(false);
  });

  it("添加只发出命令，取消只更新 visible，空选择禁用添加", async () => {
    const wrapper = await render({ selectedCount: 1 });
    const buttons = () => wrapper.findAllComponents(ElButton);
    await buttons().find(button => button.text() === "添加到模型映射")!.trigger("click");
    await buttons().find(button => button.text() === "取消")!.trigger("click");
    expect(wrapper.emitted("add")).toEqual([[]]);
    expect(wrapper.emitted("update:modelValue")).toEqual([[false]]);
    await wrapper.setProps({ selectedCount: 0 });
    expect(buttons().find(button => button.text() === "添加到模型映射")!.props("disabled")).toBe(true);
  });

  it.each([false, true])("保留空态，移动布局=%s", async isMobile => {
    const wrapper = await render({ isMobile, rows: [] });
    expect(wrapper.text()).toContain("未发现模型");
  });
});

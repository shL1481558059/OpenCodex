import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ElementPlus, { ElButton, ElCheckbox, ElDropdownItem, ElSwitch, ElTableColumn } from "element-plus";
import type { TableInstance } from "element-plus";
import type { Channel } from "../api/channels";
import ChannelRawList from "./ChannelRawList.vue";

const channels: Channel[] = [
  {
    id: "primary", name: "主渠道", owner_username: "admin", group_name: "生产",
    type: "openai", baseurl: "https://api.example.com/v1", apikey: "", auth_mode: "bearer",
    headers: {}, timeout_seconds: 60, circuit_break_duration_seconds: 30,
    retry_count: 0, priority: 10, capacity: 8, active_requests: 2, compat: {},
    models: [{ model: "gpt-4o", upstream_model: "gpt-4o" }], enabled: true, health_status: "closed",
  },
  {
    id: "image", name: "图片备用", owner_username: "viewer", group_name: "",
    type: "images", baseurl: "https://images.example.com/v1", apikey: "", auth_mode: "bearer",
    headers: {}, timeout_seconds: 60, circuit_break_duration_seconds: 30,
    retry_count: 0, priority: 5, capacity: null, active_requests: 0, compat: {},
    models: [], enabled: false, health_status: "open",
  },
];

function render(overrides = {}) {
  const wrapper = mount(ChannelRawList, {
    attachTo: document.body,
    props: {
      channels,
      isMobile: false,
      configLoading: false,
      isSuperadmin: true,
      isColumnVisible: () => true,
      allMobileChannelsSelected: false,
      someMobileChannelsSelected: false,
      selectedCount: 0,
      isChannelSelected: () => false,
      channelIndexById: (id: string) => channels.findIndex(channel => channel.id === id),
      isChannelToggleSaving: () => false,
      canResetChannelHealth: (channel: Channel) => channel.health_status === "open",
      resetChannelHealthLoadingId: "",
      ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  return wrapper;
}

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => {
  mounted.splice(0).forEach(wrapper => wrapper.unmount());
});

describe("ChannelRawList", () => {
  it("桌面向父页暴露原表格选择接口，事件携带原渠道对象", async () => {
    const wrapper = render();
    await flushPromises();
    const table = (wrapper.vm as unknown as { tableRef: TableInstance }).tableRef;
    table.toggleRowSelection(channels[1], true);
    await flushPromises();
    expect(wrapper.emitted("selection-change")?.at(-1)).toEqual([[channels[1]]]);
    table.clearSelection();
    await flushPromises();
    expect(wrapper.emitted("selection-change")?.at(-1)).toEqual([[]]);
  });

  it("切到移动时没有桌面引用，切回后新表格仍可恢复选择", async () => {
    const wrapper = render();
    await wrapper.setProps({ isMobile: true });
    expect((wrapper.vm as unknown as { tableRef: TableInstance | null }).tableRef).toBeNull();
    await wrapper.setProps({ isMobile: false });
    await flushPromises();
    const table = (wrapper.vm as unknown as { tableRef: TableInstance }).tableRef;
    table.toggleRowSelection(channels[0], true);
    await flushPromises();
    expect(wrapper.emitted("selection-change")?.at(-1)).toEqual([[channels[0]]]);
  });

  it("列设置和超管权限仍由父页决定", async () => {
    const isColumnVisible = vi.fn((key: string) => key !== "priority");
    const wrapper = render({ isSuperadmin: false, isColumnVisible });
    await flushPromises();
    const columns = wrapper.findAllComponents(ElTableColumn).map(column => column.props("prop"));
    expect(columns).not.toContain("owner_username");
    expect(columns).not.toContain("priority");
    expect(columns).toContain("name");
    expect(isColumnVisible).toHaveBeenCalledWith("priority");
  });

  it("移动全选、单选和启停发出原动作参数，不修改传入渠道", async () => {
    const wrapper = render({ isMobile: true, selectedCount: 1, someMobileChannelsSelected: true });
    const checkboxes = wrapper.findAllComponents(ElCheckbox);
    expect(checkboxes[0].props("indeterminate")).toBe(true);
    expect(wrapper.text()).toContain("已选 1 个");
    await checkboxes[0].find("input").setValue(true);
    await checkboxes[2].find("input").setValue(true);
    expect(wrapper.emitted("select-all")).toEqual([[true]]);
    expect(wrapper.emitted("select-channel")).toEqual([[channels[1], true]]);
    const switches = wrapper.findAllComponents(ElSwitch);
    switches[1].vm.$emit("change", true);
    expect(wrapper.emitted("toggle-enabled")).toEqual([[channels[1], 1, true]]);
    expect(channels[1].enabled).toBe(false);
  });

  it("移动编辑和诊断保留索引及图片渠道禁用规则", async () => {
    const wrapper = render({ isMobile: true });
    const edits = wrapper.findAllComponents(ElButton).filter(button => button.text() === "编辑");
    const tests = wrapper.findAllComponents(ElButton).filter(button => button.text() === "测试");
    await edits[1].trigger("click");
    await tests[0].trigger("click");
    expect(wrapper.emitted("edit")).toEqual([[channels[1], 1]]);
    expect(wrapper.emitted("test")).toEqual([[channels[0]]]);
    expect(tests[1].props("disabled")).toBe(true);
    expect(wrapper.text()).toContain("admin");
    await wrapper.setProps({ isSuperadmin: false });
    expect(wrapper.text()).not.toContain("所属用户");
  });

  it("更多菜单发出原渠道，重置条件与正在重置状态保持", async () => {
    const wrapper = render({ isMobile: true, resetChannelHealthLoadingId: "image" });
    const more = wrapper.findAllComponents(ElButton).find(button => button.text() === "更多")!;
    await more.trigger("click");
    await flushPromises();
    const items = wrapper.findAllComponents(ElDropdownItem);
    for (const [text, event] of [
      ["模型信息", "pricing"], ["复制", "copy"], ["删除", "delete"],
    ]) {
      await items.find(item => item.text() === text)!.find('[role="menuitem"]').trigger("click");
      expect(wrapper.emitted(event)?.[0]).toEqual([channels[0]]);
    }
    const resets = items.filter(item => item.text() === "重置可用状态");
    expect(resets.every(item => item.props("disabled"))).toBe(true);
    await wrapper.setProps({ resetChannelHealthLoadingId: "" });
    await resets[1].find('[role="menuitem"]').trigger("click");
    expect(wrapper.emitted("reset-health")).toEqual([[channels[1]]]);
  });

  it("移动空列表保留空态，加载期间禁用启停", async () => {
    const wrapper = render({ isMobile: true, configLoading: true });
    expect(wrapper.findAllComponents(ElSwitch).every(item => item.props("disabled"))).toBe(true);
    await wrapper.setProps({ channels: [], configLoading: false });
    expect(wrapper.text()).toContain("暂无渠道");
    expect(wrapper.findAllComponents(ElCheckbox)).toHaveLength(0);
  });
});

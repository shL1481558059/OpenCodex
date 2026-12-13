import { afterEach, describe, expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ElementPlus, { ElButton, ElCheckbox, ElSwitch, ElTable } from "element-plus";
import type { Channel } from "../api/channels";
import { buildGroupedChannelSections } from "../state/channelGrouping";
import ChannelGroupedList from "./ChannelGroupedList.vue";

function channel(id: string, group_name: string, type = "chat"): Channel {
  return {
    id, name: id, owner_username: "admin", group_name, type,
    baseurl: "https://api.example.com/v1", apikey: id, auth_mode: "bearer",
    headers: {}, timeout_seconds: 60, circuit_break_duration_seconds: 30,
    retry_count: 0, priority: 10, capacity: 8, active_requests: 2, compat: {},
    models: [{ model: "gpt-4o", upstream_model: "gpt-4o" }], enabled: true, health_status: "closed",
  };
}

// 未分组渠道先出现在源列表，用于固定展示排序不能替代全局动作索引。
const channels = [channel("image", "", "images"), channel("primary", "生产"), channel("backup", "生产")];
const groupedChannelSections = buildGroupedChannelSections(channels);
const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

function render(overrides = {}) {
  const wrapper = mount(ChannelGroupedList, {
    attachTo: document.body,
    props: {
      groupedChannelSections,
      channelCount: channels.length,
      isMobile: false,
      configLoading: false,
      allMobileChannelsSelected: false,
      someMobileChannelsSelected: false,
      selectedCount: 0,
      isChannelSelected: () => false,
      channelIndexById: (id: string) => channels.findIndex(item => item.id === id),
      isChannelToggleSaving: () => false,
      canResetChannelHealth: () => false,
      resetChannelHealthLoadingId: "",
      ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  return wrapper;
}

describe("ChannelGroupedList", () => {
  it("每组选择事件携带原组数据，跨组选择由父页合并", async () => {
    const wrapper = render();
    await flushPromises();
    const tables = wrapper.findAllComponents(ElTable);
    tables[0].vm.toggleRowSelection(channels[2], true);
    await flushPromises();
    expect(wrapper.emitted("selection-change")?.at(-1)).toEqual([[channels[1], channels[2]], [channels[2]]]);
    tables[1].vm.toggleRowSelection(channels[0], true);
    await flushPromises();
    expect(wrapper.emitted("selection-change")?.at(-1)).toEqual([[channels[0]], [channels[0]]]);
  });

  it.each([false, true])("排序后的编辑与启停仍使用源列表索引，移动布局=%s", async isMobile => {
    const wrapper = render({ isMobile });
    await flushPromises();
    const edits = wrapper.findAllComponents(ElButton).filter(button => button.text() === "编辑");
    await edits[0].trigger("click");
    expect(wrapper.emitted("edit")).toEqual([[channels[1], 1]]);
    wrapper.findAllComponents(ElSwitch)[0].vm.$emit("change", false);
    expect(wrapper.emitted("toggle-enabled")).toEqual([[channels[1], 1, false]]);
    expect(channels[1].enabled).toBe(true);
  });

  it("移动全选和单选读取父页状态，图片渠道诊断仍禁用", async () => {
    const wrapper = render({
      isMobile: true, selectedCount: 1, someMobileChannelsSelected: true,
      isChannelSelected: (item: Channel) => item.id === "backup",
    });
    const checkboxes = wrapper.findAllComponents(ElCheckbox);
    expect(checkboxes[0].props("indeterminate")).toBe(true);
    expect(checkboxes[2].props("modelValue")).toBe(true);
    expect(wrapper.text()).toContain("已选 1 个");
    await checkboxes[0].find("input").setValue(true);
    await checkboxes[1].find("input").setValue(true);
    expect(wrapper.emitted("select-all")).toEqual([[true]]);
    expect(wrapper.emitted("select-channel")).toEqual([[channels[1], true]]);
    const tests = wrapper.findAllComponents(ElButton).filter(button => button.text() === "测试");
    await tests[0].trigger("click");
    expect(wrapper.emitted("test")).toEqual([[channels[1]]]);
    expect(tests[2].props("disabled")).toBe(true);
  });

  it("父页运行时快照更新后展示统计、容量与健康，不缓存旧分组", async () => {
    const wrapper = render({ isMobile: true });
    const updated = channels.map(item => item.id === "primary"
      ? { ...item, enabled: false, active_requests: 5, health_status: "open" }
      : item);
    await wrapper.setProps({ groupedChannelSections: buildGroupedChannelSections(updated) });
    const firstSection = wrapper.findAll(".channel-group-section")[0];
    expect(firstSection.find(".channel-group-title").text()).toContain("启用 1");
    expect(firstSection.text()).toContain("5 / 8");
    expect(firstSection.text()).toContain("熔断开启");
    expect(wrapper.findAllComponents(ElSwitch)[0].props("modelValue")).toBe(false);
  });

  it("空态和加载期间启停禁用保持", async () => {
    const wrapper = render({ configLoading: true });
    await flushPromises();
    expect(wrapper.findAllComponents(ElSwitch).every(item => item.props("disabled"))).toBe(true);
    await wrapper.setProps({ groupedChannelSections: [], channelCount: 0, isMobile: true });
    expect(wrapper.text()).toContain("暂无渠道");
    expect(wrapper.findAllComponents(ElCheckbox)).toHaveLength(0);
  });
});

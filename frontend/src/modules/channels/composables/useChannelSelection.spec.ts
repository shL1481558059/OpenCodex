import { describe, expect, it } from "vitest";
import { ref } from "vue";
import type { Channel } from "../api/channels";
import { useChannelSelection } from "./useChannelSelection";

function channel(id: string): Channel {
  return {
    id, name: id, owner_username: "admin", group_name: "", type: "chat",
    baseurl: "", apikey: "", auth_mode: "bearer", headers: {}, compat: {}, models: [],
    timeout_seconds: 60, circuit_break_duration_seconds: 30, retry_count: 0, priority: 1,
    capacity: null, active_requests: 0, enabled: true, health_status: "closed",
  };
}

function createSelection() {
  const channels = ref([channel("first"), channel("second"), channel("third")]);
  return { channels, ...useChannelSelection(channels) };
}

describe("useChannelSelection", () => {
  it("空列表没有全选或部分选中", () => {
    const state = useChannelSelection(ref<Channel[]>([]));
    expect(state.allMobileChannelsSelected.value).toBe(false);
    expect(state.someMobileChannelsSelected.value).toBe(false);
  });

  it("移动单选去重、取消按 ID，保持原选择顺序", () => {
    const state = createSelection();
    const [first, second] = state.channels.value;
    state.setMobileChannelSelection(second, true);
    state.setMobileChannelSelection(first, true);
    state.setMobileChannelSelection({ ...second }, true);
    expect(state.selectedChannels.value).toEqual([second, first]);
    expect(state.isChannelSelected({ ...first })).toBe(true);
    expect(state.someMobileChannelsSelected.value).toBe(true);
    state.setMobileChannelSelection({ ...second }, false);
    expect(state.selectedChannels.value).toEqual([first]);
  });

  it("全选复制列表，不复用数组；取消清空", () => {
    const state = createSelection();
    state.toggleAllMobileChannels(true);
    expect(state.selectedChannels.value).toEqual(state.channels.value);
    expect(state.selectedChannels.value).not.toBe(state.channels.value);
    expect(state.allMobileChannelsSelected.value).toBe(true);
    expect(state.someMobileChannelsSelected.value).toBe(false);
    state.toggleAllMobileChannels(false);
    expect(state.selectedChannels.value).toEqual([]);
  });

  it("桌面选择替换当前选择，原非数组事件继续清空", () => {
    const state = createSelection();
    const selection = [state.channels.value[1]];
    state.handleChannelSelectionChange(selection);
    expect(state.selectedChannels.value).toEqual(selection);
    state.handleChannelSelectionChange(null);
    expect(state.selectedChannels.value).toEqual([]);
  });

  it("跨组选择只替换当前组，保留其他组的选择", () => {
    const state = createSelection();
    const [first, second, third] = state.channels.value;
    state.handleChannelSelectionChange([third, first]);
    state.handleGroupedSelectionChange([first, second], [second]);
    expect(state.selectedChannels.value).toEqual([third, second]);
    state.handleGroupedSelectionChange([third], []);
    expect(state.selectedChannels.value).toEqual([second]);
  });

  it("原空组与非数组事件不影响其他组成员", () => {
    const state = createSelection();
    const [first, second] = state.channels.value;
    state.handleChannelSelectionChange([first, second]);
    state.handleGroupedSelectionChange(null, null);
    expect(state.selectedChannels.value).toEqual([first, second]);
    state.handleGroupedSelectionChange([first], undefined);
    expect(state.selectedChannels.value).toEqual([second]);
  });

  it("刷新后保留 ID，删除不再存在的选择，引用和顺序跟随新列表", () => {
    const state = createSelection();
    state.toggleAllMobileChannels(true);
    const latest = [{ ...state.channels.value[1], name: "更新" }, { ...state.channels.value[0] }];
    state.channels.value = latest;
    state.reconcileSelectedChannels();
    expect(state.selectedChannels.value).toEqual(latest);
    expect(state.selectedChannels.value[0]).toBe(state.channels.value[0]);
    expect(state.isChannelSelected(channel("third"))).toBe(false);
  });

  it("无 ID 的移动动作保留原无操作语义", () => {
    const state = createSelection();
    state.setMobileChannelSelection(channel("first"), true);
    state.setMobileChannelSelection(null, true);
    state.setMobileChannelSelection({ ...channel(""), id: "" }, false);
    expect(state.selectedChannels.value.map(item => item.id)).toEqual(["first"]);
    expect(state.isChannelSelected(undefined)).toBe(false);
  });
});

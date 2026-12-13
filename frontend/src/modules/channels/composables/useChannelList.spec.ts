import { describe, expect, it, vi } from "vitest";
import { useChannelList, type ChannelListApi } from "./useChannelList";
import type { Channel } from "../api/channels";

function channel(id: string, overrides: Partial<Channel> = {}): Channel {
  return {
    owner_username: "alice",
    id,
    name: id,
    group_name: "",
    type: "chat",
    baseurl: "https://example.com",
    apikey: "key",
    auth_mode: "config",
    headers: {},
    timeout_seconds: 120,
    circuit_break_duration_seconds: 0,
    retry_count: 3,
    priority: 0,
    capacity: 3,
    active_requests: 0,
    compat: {},
    models: [],
    enabled: true,
    health_status: "healthy",
    ...overrides
  };
}

function createApi(overrides: Partial<ChannelListApi> = {}): ChannelListApi {
  return {
    listChannels: vi.fn(async () => ({ channels: [] })),
    getChannel: vi.fn(async (id: string) => channel(id)),
    createChannel: vi.fn(async () => channel("new")),
    updateChannel: vi.fn(async (_id: string, payload) => channel(payload.id)),
    batchUpdateChannels: vi.fn(async () => ({})),
    deleteChannel: vi.fn(async () => ({ deleted: true })),
    bulkImportChannels: vi.fn(async () => ({})),
    resetChannelHealth: vi.fn(async () => ({})),
    ...overrides
  };
}

describe("useChannelList.loadChannels", () => {
  it("加载列表并传递 AbortSignal", async () => {
    const api = createApi({
      listChannels: vi.fn(async () => ({ channels: [channel("c1")] }))
    });
    const list = useChannelList({ api });
    await list.loadChannels();

    expect(list.channels.value.map((item) => item.id)).toEqual(["c1"]);
    expect(list.loading.value).toBe(false);
    expect(api.listChannels).toHaveBeenCalledWith(expect.any(AbortSignal));
  });

  it("旧响应在更新的请求之后返回时被丢弃", async () => {
    const resolvers: Array<(value: { channels: Channel[] }) => void> = [];
    const api = createApi({
      listChannels: vi.fn((_signal?: AbortSignal) => new Promise<{ channels: Channel[] }>((resolve) => {
        resolvers.push(resolve);
      }))
    });
    const list = useChannelList({ api });
    const first = list.loadChannels();
    const second = list.loadChannels();

    resolvers[1]({ channels: [channel("new")] });
    await second;
    resolvers[0]({ channels: [channel("old")] });
    await first;

    expect(list.channels.value.map((item) => item.id)).toEqual(["new"]);
  });

  it("dispose 后旧响应不再写入", async () => {
    const resolvers: Array<(value: { channels: Channel[] }) => void> = [];
    const api = createApi({
      listChannels: vi.fn(() => new Promise<{ channels: Channel[] }>((resolve) => {
        resolvers.push(resolve);
      }))
    });
    const list = useChannelList({ api });
    const pending = list.loadChannels();
    list.dispose();
    resolvers[0]({ channels: [channel("late")] });
    await pending;

    expect(list.channels.value).toEqual([]);
  });

  it("加载失败抛出错误并复位 loading", async () => {
    const api = createApi({
      listChannels: vi.fn(async () => {
        throw new Error("加载失败");
      })
    });
    const list = useChannelList({ api });
    await expect(list.loadChannels()).rejects.toThrow("加载失败");
    expect(list.loading.value).toBe(false);
  });
});

describe("useChannelList.toggleChannelEnabled", () => {
  it.each([true, false, "true", 1])("开关值 %s 继续只把严格 true 视为启用", async value => {
    const enabled = value === true;
    const api = createApi({
      listChannels: vi.fn(async () => ({ channels: [channel("c1", { enabled: false })] })),
      getChannel: vi.fn(async id => channel(id, { enabled })),
    });
    const list = useChannelList({ api });
    await list.loadChannels();
    expect(await list.toggleChannelEnabled(list.channels.value[0], 0, value)).toBe(enabled);
    expect(api.updateChannel).toHaveBeenCalledWith("c1", expect.objectContaining({ enabled }));
    expect(list.channels.value[0].enabled).toBe(enabled);
  });

  it("乐观移动后写回服务端并单条刷新", async () => {
    const api = createApi({
      listChannels: vi.fn(async () => ({
        channels: [channel("c1", { enabled: true }), channel("c2", { enabled: false })]
      }))
    });
    const list = useChannelList({ api });
    await list.loadChannels();

    await list.toggleChannelEnabled(list.channels.value[1], 1, true);

    expect(list.channels.value.map((item) => item.id)).toEqual(["c2", "c1"]);
    expect(api.updateChannel).toHaveBeenCalledTimes(1);
    expect(api.getChannel).toHaveBeenCalledWith("c2");
  });

  it("保存失败时回滚列表并抛出错误", async () => {
    const api = createApi({
      listChannels: vi.fn(async () => ({
        channels: [channel("c1", { enabled: true }), channel("c2", { enabled: false })]
      })),
      updateChannel: vi.fn(async () => {
        throw new Error("更新失败");
      })
    });
    const list = useChannelList({ api });
    await list.loadChannels();
    const before = list.channels.value.map((item) => item.id);

    await expect(list.toggleChannelEnabled(list.channels.value[1], 1, true)).rejects.toThrow(
      "更新失败"
    );
    expect(list.channels.value.map((item) => item.id)).toEqual(before);
    expect(list.channels.value[1].enabled).toBe(false);
    expect(list.isToggleSaving(list.channels.value[1], 1)).toBe(false);
  });
});

describe("useChannelList 其他操作", () => {
  it("批量编辑弹窗 dirty：勾选字段才脏，重置/提交成功后复位", async () => {
    const api = createApi();
    const list = useChannelList({ api });

    list.openBulkEdit([channel("c1"), channel("c2")]);
    expect(list.bulkEditDirty.value).toBe(false);

    list.bulkEditFields.priority = true;
    expect(list.bulkEditDirty.value).toBe(true);

    await list.applyBulkChannelEdit([channel("c1"), channel("c2")]);
    // 提交成功后草稿已消费，脏状态立即复位。
    expect(list.bulkEditDirty.value).toBe(false);
    list.bulkEditFields.capacity = true;
    list.resetBulkEdit();
    expect(list.bulkEditFields).toEqual({
      group_name: false,
      enabled: false,
      priority: false,
      capacity: false,
      timeout_seconds: false,
      retry_count: false,
      circuit_break_duration_seconds: false
    });
  });

  it("批量编辑提交 channel_ids + patch", async () => {
    const api = createApi();
    const list = useChannelList({ api });
    list.openBulkEdit([channel("c1"), channel("c2")]);
    list.bulkEditFields.priority = true;
    list.bulkEditDraft.priority = 5;

    const count = await list.applyBulkChannelEdit([channel("c1"), channel("c2")]);

    expect(count).toBe(2);
    expect(api.batchUpdateChannels).toHaveBeenCalledWith({
      channel_ids: ["c1", "c2"],
      patch: { priority: 5 }
    });
    expect(list.bulkEditSaving.value).toBe(false);
  });

  it("导入文件解析失败时不发起请求", async () => {
    const api = createApi();
    const list = useChannelList({ api });
    const file = new File([JSON.stringify({ foo: 1 })], "channels.json", { type: "application/json" });

    await expect(list.importChannelsFromFile(file)).rejects.toThrow(
      "导入文件格式不正确：缺少 channels 数组"
    );
    expect(api.bulkImportChannels).not.toHaveBeenCalled();
  });

  it("导入文件校验通过后提交 channels", async () => {
    const api = createApi();
    const list = useChannelList({ api });
    const channels = [{ id: "c1", name: "渠道", baseurl: "https://example.com" }];
    const file = new File([JSON.stringify({ channels })], "channels.json", { type: "application/json" });

    await list.importChannelsFromFile(file);
    expect(api.bulkImportChannels).toHaveBeenCalledWith(channels);
  });

  it("运行时快照合并进列表", async () => {
    const api = createApi({
      listChannels: vi.fn(async () => ({ channels: [channel("c1")] }))
    });
    const list = useChannelList({ api });
    await list.loadChannels();
    list.applyRuntimePayload({ channels: [{ id: "c1", active_requests: 3, health_status: "open" }] });

    expect(list.channels.value[0]).toMatchObject({ active_requests: 3, health_status: "open" });
  });

  it("删除不存在的渠道抛错", async () => {
    const api = createApi();
    const list = useChannelList({ api });
    await expect(list.deleteChannelById("missing")).rejects.toThrow("渠道 id 不存在");
  });
});

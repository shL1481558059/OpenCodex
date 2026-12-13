import { describe, expect, it, vi } from "vitest";
import { reactive, ref } from "vue";
import type { DiscoverModelsResponse, JsonObject } from "../api/channels";
import { createCompatTexts, defaultChannel } from "../state/channelDraft";
import {
  useChannelModelDiscovery,
  type ChannelDiscoveryTable,
  type DiscoveredModelRow,
} from "./useChannelModelDiscovery";

function createDiscovery() {
  const draft = reactive({
    ...defaultChannel(), name: "保存前草稿", baseurl: "https://example.com/v1", apikey: "mock-key",
    models: [{ model: "mapped", upstream_model: "upstream" }],
  });
  const headersText = ref('{"X-Test":"value"}');
  const table = ref<ChannelDiscoveryTable | null>(null);
  const api = vi.fn(async (_payload: JsonObject, _signal?: AbortSignal): Promise<DiscoverModelsResponse> => ({
    models: ["mapped", "upstream", "new", "new"],
  }));
  const onEmpty = vi.fn();
  const onError = vi.fn();
  const onAdded = vi.fn();
  const discovery = useChannelModelDiscovery({
    draft, compatTexts: reactive(createCompatTexts()), headersText, table, api, onEmpty, onError, onAdded,
  });
  return { discovery, draft, headersText, table, api, onEmpty, onError, onAdded };
}

describe("useChannelModelDiscovery", () => {
  it("初始化不请求，发现读取当前未保存草稿并默认选择新模型", async () => {
    const { discovery, draft, api } = createDiscovery();
    expect(api).not.toHaveBeenCalled();
    draft.name = "当前草稿";
    await discovery.discover();
    expect(api).toHaveBeenCalledWith(expect.objectContaining({
      name: "当前草稿", baseurl: "https://example.com/v1", headers: { "X-Test": "value" },
    }), expect.any(AbortSignal));
    expect(discovery.rows.value).toEqual([
      { model: "mapped", exists: true }, { model: "upstream", exists: true }, { model: "new", exists: false },
    ]);
    expect(discovery.selected.value).toEqual(["new"]);
    expect(discovery.loading.value).toBe(false);
    expect(discovery.visible.value).toBe(true);
  });

  it("桌面默认选择先清空再选新行，选择事件仍写回原模型名", async () => {
    const { discovery, table } = createDiscovery();
    const selected: DiscoveredModelRow[] = [];
    const clearSelection = vi.fn(() => {
      selected.length = 0;
      discovery.handleSelectionChange([]);
    });
    const toggleRowSelection = vi.fn((row: DiscoveredModelRow) => {
      selected.push(row);
      discovery.handleSelectionChange([...selected]);
    });
    table.value = { clearSelection, toggleRowSelection };
    await discovery.discover();
    expect(clearSelection).toHaveBeenCalledOnce();
    expect(toggleRowSelection).toHaveBeenCalledWith({ model: "new", exists: false }, true);
    expect(discovery.selected.value).toEqual(["new"]);
  });

  it("空结果在 loading 结束前提示，不额外隐藏已打开弹窗", async () => {
    const { discovery, api, onEmpty } = createDiscovery();
    await discovery.discover();
    api.mockResolvedValueOnce({ models: [] });
    onEmpty.mockImplementation(() => expect(discovery.loading.value).toBe(true));
    await discovery.discover();
    expect(onEmpty).toHaveBeenCalledOnce();
    expect(discovery.rows.value).toEqual([]);
    expect(discovery.selected.value).toEqual([]);
    expect(discovery.visible.value).toBe(true);
    expect(discovery.loading.value).toBe(false);
  });

  it("重复请求取消旧 signal，旧响应不落地或清除新请求 loading", async () => {
    const { discovery, api, onError } = createDiscovery();
    const resolve: Array<(data: DiscoverModelsResponse) => void> = [];
    api.mockImplementation(() => new Promise(done => { resolve.push(done); }));
    const first = discovery.discover();
    const firstSignal = api.mock.calls[0][1];
    const second = discovery.discover();
    expect(firstSignal?.aborted).toBe(true);
    resolve[0]({ models: ["old"] });
    await first;
    expect(discovery.loading.value).toBe(true);
    expect(discovery.rows.value).toEqual([]);
    resolve[1]({ models: ["current"] });
    await second;
    expect(discovery.selected.value).toEqual(["current"]);
    expect(onError).not.toHaveBeenCalled();
  });

  it("卸载释放按原顺序取消和失效，不新增 UI 重置", async () => {
    const { discovery, api, onEmpty, onError } = createDiscovery();
    let resolve!: (data: DiscoverModelsResponse) => void;
    api.mockImplementation(() => new Promise(done => { resolve = done; }));
    const pending = discovery.discover();
    const signal = api.mock.calls[0][1];
    discovery.dispose();
    expect(signal?.aborted).toBe(true);
    resolve({ models: ["late"] });
    await pending;
    expect(discovery.rows.value).toEqual([]);
    expect(discovery.visible.value).toBe(false);
    expect(discovery.loading.value).toBe(true);
    expect(onEmpty).not.toHaveBeenCalled();
    expect(onError).not.toHaveBeenCalled();
  });

  it("错误回调仍在 loading 清理前调用，保留原错误对象", async () => {
    const { discovery, api, onError } = createDiscovery();
    const error = new Error("upstream failed");
    api.mockRejectedValueOnce(error);
    onError.mockImplementation(() => expect(discovery.loading.value).toBe(true));
    await discovery.discover();
    expect(onError).toHaveBeenCalledWith(error);
    expect(discovery.loading.value).toBe(false);
  });

  it("AbortError 不提示，当前请求的 finally 仍清理 loading", async () => {
    const { discovery, api, onError } = createDiscovery();
    api.mockRejectedValueOnce(new DOMException("aborted", "AbortError"));
    await discovery.discover();
    expect(onError).not.toHaveBeenCalled();
    expect(discovery.loading.value).toBe(false);
  });

  it("请求头构建失败不请求，沿原错误回调处理", async () => {
    const { discovery, headersText, api, onError } = createDiscovery();
    headersText.value = "[]";
    await discovery.discover();
    expect(api).not.toHaveBeenCalled();
    expect(onError.mock.calls[0][0]).toMatchObject({ message: "请求头必须是 JSON 对象" });
    expect(discovery.loading.value).toBe(false);
  });

  it("移动选择去重并排除已存在行，桌面事件仍直接接受行列表", () => {
    const { discovery } = createDiscovery();
    discovery.setSelection({ model: "new", exists: false }, true);
    discovery.setSelection({ model: "new", exists: false }, true);
    discovery.setSelection({ model: "mapped", exists: true }, true);
    expect(discovery.selected.value).toEqual(["new"]);
    expect(discovery.isSelected("new")).toBe(true);
    discovery.setSelection({ model: "new", exists: false }, false);
    expect(discovery.selected.value).toEqual([]);
    discovery.handleSelectionChange([{ model: "mapped", exists: true }]);
    expect(discovery.selected.value).toEqual(["mapped"]);
  });

  it("写回同一模型数组，提示先于关闭和选择清空，重复不添加", async () => {
    const { discovery, draft, onAdded } = createDiscovery();
    await discovery.discover();
    const models = draft.models;
    discovery.handleSelectionChange([
      { model: "new", exists: false }, { model: "mapped", exists: true }, { model: "new", exists: false },
    ]);
    onAdded.mockImplementation(() => {
      expect(discovery.visible.value).toBe(true);
      expect(discovery.selected.value).toHaveLength(3);
      expect(draft.models).toHaveLength(2);
    });
    discovery.addSelected();
    expect(onAdded).toHaveBeenCalledWith(1);
    expect(draft.models).toBe(models);
    expect(draft.models[1]).toEqual({ model: "new", upstream_model: "new" });
    expect(discovery.visible.value).toBe(false);
    expect(discovery.selected.value).toEqual([]);
  });

  it("没有新增映射时不提示，但仍关闭并清空选择", async () => {
    const { discovery, onAdded } = createDiscovery();
    await discovery.discover();
    discovery.handleSelectionChange([{ model: "mapped", exists: true }]);
    discovery.addSelected();
    expect(onAdded).not.toHaveBeenCalled();
    expect(discovery.visible.value).toBe(false);
    expect(discovery.selected.value).toEqual([]);
  });

  it("仅隐藏弹窗不新增取消，原在途成功仍可再次显示", async () => {
    const { discovery, api } = createDiscovery();
    let resolve!: (data: DiscoverModelsResponse) => void;
    api.mockImplementation(() => new Promise(done => { resolve = done; }));
    const pending = discovery.discover();
    discovery.visible.value = false;
    expect(api.mock.calls[0][1]?.aborted).toBe(false);
    resolve({ models: ["new"] });
    await pending;
    expect(discovery.visible.value).toBe(true);
  });
});

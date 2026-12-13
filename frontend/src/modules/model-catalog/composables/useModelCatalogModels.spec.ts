/* eslint-disable vue/one-component-per-file -- 测试中用多个最小宿主组件提供 router 上下文 */
import { describe, expect, it, vi, beforeEach } from "vitest";
import { defineComponent } from "vue";
import { mount, type VueWrapper } from "@vue/test-utils";
import { createMemoryHistory, createRouter, type Router } from "vue-router";

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  info: vi.fn(),
  warning: vi.fn(),
}));

const apiMock = vi.hoisted(() => ({
  listModelInfos: vi.fn(),
  deleteModelInfo: vi.fn(),
}));
vi.mock("../api/modelCatalog", () => apiMock);

import { useModelCatalogModels } from "./useModelCatalogModels";
import type { ModelInfo } from "../api/modelCatalog";

function makeModel(index: number, overrides: Partial<ModelInfo> = {}): ModelInfo {
  return {
    id: `model-${index}`,
    provider_code: "openai",
    provider_name: "OpenAI",
    model_key: `gpt-test-${index}`,
    display_name: `GPT Test ${index}`,
    match_type: "exact",
    match_pattern: `gpt-test-${index}`,
    match_patterns: [`gpt-test-${index}`],
    catalog: {},
    capabilities: {},
    enabled: true,
    pricing: null,
    ...overrides,
  };
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res) => {
    resolve = res;
  });
  return { promise, resolve };
}

let wrappers: VueWrapper[] = [];

async function setupModels(initialUrl = "/model-catalog") {
  const router: Router = createRouter({
    history: createMemoryHistory(),
    routes: [{ path: "/model-catalog", name: "catalog", component: defineComponent({ render: () => null }) }],
  });
  await router.push(initialUrl);
  await router.isReady();

  let api!: ReturnType<typeof useModelCatalogModels>;
  const wrapper = mount(
    defineComponent({
      setup() {
        api = useModelCatalogModels({
          onSuccess: messageMock.success,
          onError: messageMock.error,
        });
        return () => null;
      },
    }),
    { global: { plugins: [router] } },
  );
  wrappers.push(wrapper);
  return { router, api };
}

beforeEach(() => {
  wrappers.forEach((wrapper) => wrapper.unmount());
  wrappers = [];
  Object.values(messageMock).forEach((fn) => fn.mockClear());
  Object.values(apiMock).forEach((fn) => fn.mockClear());
});

describe("useModelCatalogModels URL 视图状态", () => {
  it("从 route.query 恢复筛选与分页", async () => {
    const { api } = await setupModels("/model-catalog?provider=openai&query=gpt&enabled=false&page=3&pageSize=50");
    expect(api.state).toMatchObject({ provider: "openai", query: "gpt", enabled: false, page: 3, pageSize: 50 });
    expect(api.filters).toMatchObject({ query: "gpt", enabled: false });
  });

  it("搜索提交草稿、重置页码并写回 URL", async () => {
    apiMock.listModelInfos.mockResolvedValue({ models: [makeModel(1)] });
    const { router, api } = await setupModels("/model-catalog?page=3");
    api.filters.query = "  claude  ";
    api.filters.enabled = true;
    await api.loadModels();

    expect(apiMock.listModelInfos).toHaveBeenCalledWith({ query: "claude", enabled: true }, expect.any(AbortSignal));
    expect(api.state.page).toBe(1);
    await vi.waitFor(() => {
      expect(router.currentRoute.value.query).toMatchObject({ query: "claude", enabled: "true" });
    });
    expect(router.currentRoute.value.query.page).toBeUndefined();
  });

  it("切换供应商写入 provider 并重新查询", async () => {
    apiMock.listModelInfos.mockResolvedValue({ models: [] });
    const { router, api } = await setupModels();
    await api.setProvider("anthropic");
    expect(apiMock.listModelInfos).toHaveBeenLastCalledWith({ provider: "anthropic" }, expect.any(AbortSignal));
    await vi.waitFor(() => {
      expect(router.currentRoute.value.query.provider).toBe("anthropic");
    });
  });

  it("分页只同步 URL，不重新请求列表", async () => {
    apiMock.listModelInfos.mockResolvedValue({ models: Array.from({ length: 60 }, (_, index) => makeModel(index)) });
    const { router, api } = await setupModels();
    await api.load();
    expect(api.pagedModels.value).toHaveLength(25);
    const requestCount = apiMock.listModelInfos.mock.calls.length;

    api.page.value = 2;
    expect(api.pagedModels.value).toHaveLength(25);
    expect(api.pagedModels.value[0].id).toBe("model-25");
    expect(apiMock.listModelInfos.mock.calls.length).toBe(requestCount);
    await vi.waitFor(() => {
      expect(router.currentRoute.value.query.page).toBe("2");
    });

    // 每页数量变化只收敛越界页码，不重新请求
    api.pageSize.value = 50;
    expect(api.state.page).toBe(2);
    expect(api.pagedModels.value).toHaveLength(10);
    await vi.waitFor(() => {
      expect(router.currentRoute.value.query.pageSize).toBe("50");
    });

    api.page.value = 9;
    expect(api.state.page).toBe(2);
    expect(apiMock.listModelInfos.mock.calls.length).toBe(requestCount);
  });

  it("页码越界时收敛到最后一页", async () => {
    apiMock.listModelInfos.mockResolvedValue({ models: Array.from({ length: 10 }, (_, index) => makeModel(index)) });
    const { api } = await setupModels("/model-catalog?page=9");
    await api.load();
    expect(api.page.value).toBe(1);
  });

  it("旧列表响应不会覆盖新响应（代次守卫）", async () => {
    const stale = deferred<{ models: ModelInfo[] }>();
    const fresh = deferred<{ models: ModelInfo[] }>();
    apiMock.listModelInfos.mockReturnValueOnce(stale.promise).mockReturnValueOnce(fresh.promise);

    const { api } = await setupModels();
    const first = api.load();
    const second = api.load();
    fresh.resolve({ models: [makeModel(2)] });
    await second;
    stale.resolve({ models: [makeModel(1)] });
    await first;

    expect(api.models.value.map((model) => model.id)).toEqual(["model-2"]);
  });

  it("外部修改 URL 时重新查询", async () => {
    apiMock.listModelInfos.mockResolvedValue({ models: [] });
    const { router, api } = await setupModels();
    await router.replace({ query: { provider: "anthropic", page: "2" } });
    await vi.waitFor(() => {
      expect(api.state.provider).toBe("anthropic");
      expect(api.state.page).toBe(2);
    });
    expect(apiMock.listModelInfos).toHaveBeenLastCalledWith({ provider: "anthropic" }, expect.any(AbortSignal));
  });
});

describe("useModelCatalogModels 列表操作", () => {
  it("加载错误在 loading 清理前提示并保留原列表/选择", async () => {
    apiMock.listModelInfos.mockResolvedValueOnce({ models: [makeModel(1)] });
    const { api } = await setupModels();
    await api.load();
    api.selection.value = ["model-1"];
    apiMock.listModelInfos.mockRejectedValueOnce(new Error("list failed"));
    messageMock.error.mockImplementationOnce(() => expect(api.modelsLoading.value).toBe(true));
    await expect(api.load()).resolves.toBe(false);
    expect(messageMock.error).toHaveBeenCalledOnce();
    expect(messageMock.error).toHaveBeenCalledWith("list failed");
    expect(api.models.value[0].id).toBe("model-1");
    expect(api.selection.value).toEqual(["model-1"]);
    expect(api.modelsLoading.value).toBe(false);
  });

  it("删除后的加载失败仍保留原错误再成功提示顺序", async () => {
    apiMock.deleteModelInfo.mockResolvedValueOnce({});
    apiMock.listModelInfos.mockRejectedValueOnce(new Error("reload failed"));
    const { api } = await setupModels();
    await expect(api.removeModel(makeModel(1))).resolves.toBe(true);
    expect(messageMock.error).toHaveBeenCalledWith("reload failed");
    expect(messageMock.success).toHaveBeenCalledWith("模型已停用");
    expect(messageMock.error.mock.invocationCallOrder[0]).toBeLessThan(messageMock.success.mock.invocationCallOrder[0]);
  });

  it("卸载后在途加载失败不提示或写入", async () => {
    let reject!: (error: Error) => void;
    apiMock.listModelInfos.mockReturnValueOnce(new Promise((_resolve, failed) => { reject = failed; }));
    const { api } = await setupModels();
    const pending = api.load();
    wrappers.pop()!.unmount();
    reject(new Error("disposed failure"));
    await expect(pending).resolves.toBe(false);
    expect(messageMock.error).not.toHaveBeenCalled();
    expect(api.models.value).toEqual([]);
  });

  it("删除/停用后刷新列表并提示", async () => {
    apiMock.listModelInfos.mockResolvedValue({ models: [makeModel(1, { enabled: false })] });
    apiMock.deleteModelInfo.mockResolvedValue({ model: makeModel(1) });
    const { api } = await setupModels();
    await api.removeModel(makeModel(1, { enabled: false }));
    expect(apiMock.deleteModelInfo).toHaveBeenCalledWith("model-1");
    expect(messageMock.success).toHaveBeenCalledWith("模型已删除");
    expect(apiMock.listModelInfos).toHaveBeenCalled();
  });

  it("批量接口失败时提示错误且保留选择", async () => {
    apiMock.listModelInfos.mockResolvedValue({ models: [makeModel(1)] });
    apiMock.deleteModelInfo.mockRejectedValue(new Error("删除失败"));
    const { api } = await setupModels();
    api.selection.value = ["model-1"];
    await api.removeModel(makeModel(1));
    expect(messageMock.error).toHaveBeenCalledWith("删除失败");
    expect(api.selection.value).toEqual(["model-1"]);
  });

  it("全选与取消全选、服务端行回填", async () => {
    apiMock.listModelInfos.mockResolvedValue({ models: [makeModel(1), makeModel(2)] });
    const { api } = await setupModels();
    await api.load();
    api.toggleSelectAll();
    expect(api.selection.value).toEqual(["model-1", "model-2"]);
    expect(api.selectedAll.value).toBe(true);
    expect(api.selectedModels.value).toHaveLength(2);
    api.toggleSelectAll();
    expect(api.selection.value).toEqual([]);

    api.applyServerModel(makeModel(1, { display_name: "服务端" }));
    expect(api.models.value[0].display_name).toBe("服务端");
  });
});

import { afterEach, describe, expect, it, vi } from "vitest";
import { effectScope, nextTick, ref, type EffectScope } from "vue";
import { useLogsViewState } from "./useLogsViewState";
import { toLogsQuery } from "../state/logQuery";

const NOW = Date.UTC(2026, 0, 2, 3, 4, 5);

interface Harness {
  state: ReturnType<typeof useLogsViewState>;
  routeQuery: ReturnType<typeof ref<Record<string, unknown>>>;
  writeQuery: ReturnType<typeof vi.fn>;
  applyFilters: ReturnType<typeof vi.fn>;
}

function createHarness(
  query: Record<string, unknown> = {},
  now: () => number = () => NOW
): { harness: Harness; scope: EffectScope } {
  const routeQuery = ref<Record<string, unknown>>(query);
  const writeQuery = vi.fn();
  const applyFilters = vi.fn(async () => true);
  let state!: ReturnType<typeof useLogsViewState>;
  const scope = effectScope();
  scope.run(() => {
    state = useLogsViewState({
      routeQuery,
      writeQuery,
      now,
      applyFilters
    });
  });
  return { harness: { state, routeQuery, writeQuery, applyFilters }, scope };
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((res) => {
    resolve = res;
  });
  return { promise, resolve };
}

let currentScope: EffectScope | null = null;

afterEach(() => {
  currentScope?.stop();
  currentScope = null;
});

describe("useLogsViewState", () => {
  it.each(["default", "1h", "6h", "24h", "7d"])(
    "时间预设 %s 自动刷新时，毫秒级时钟变化不会产生未应用更改",
    async (range) => {
      let clock = NOW;
      const created = createHarness({ range }, () => clock++);
      currentScope = created.scope;
      const { state, applyFilters } = created.harness;
      expect(state.filtersDirty.value).toBe(false);
      expect(state.activeFilterChips.value).toEqual([]);
      const initialFrom = state.appliedFilters.created_from!.getTime();

      for (let refresh = 0; refresh < 2; refresh++) {
        expect(await state.refresh()).toBe(true);
        expect(state.filtersDirty.value).toBe(false);
        expect(state.draftFilters.created_from?.getTime()).toBe(state.appliedFilters.created_from?.getTime());
        expect(state.draftFilters.created_to?.getTime()).toBe(state.appliedFilters.created_to?.getTime());
      }

      expect(state.appliedFilters.created_from!.getTime()).toBeGreaterThan(initialFrom);
      expect(state.activeFilterChips.value).toEqual([]);
      expect(applyFilters).toHaveBeenCalledTimes(2);
    }
  );

  it("切换时间预设再切回原选项，不会把重新生成的时间戳判为未应用更改", () => {
    let clock = NOW;
    const created = createHarness({}, () => clock++);
    currentScope = created.scope;
    const { state } = created.harness;

    state.draftTimePreset.value = "1h";
    state.handleTimePresetChange("1h");
    expect(state.filtersDirty.value).toBe(true);

    state.draftTimePreset.value = "default";
    state.handleTimePresetChange("default");
    expect(state.filtersDirty.value).toBe(false);
  });

  it("自动刷新保留真实的筛选草稿，撤销草稿修改后恢复无更改状态", async () => {
    let clock = NOW;
    const created = createHarness({}, () => clock++);
    currentScope = created.scope;
    const { state } = created.harness;

    state.draftFilters.model = "gpt-5";
    expect(state.filtersDirty.value).toBe(true);
    await state.refresh();
    expect(state.filtersDirty.value).toBe(true);
    expect(state.draftFilters.model).toBe("gpt-5");
    expect(state.appliedFilters.model).toBe("");
    expect(state.activeFilterChips.value).toEqual([]);

    state.draftFilters.model = "";
    expect(state.filtersDirty.value).toBe(false);
  });

  it("仅修改快捷标识字段也会提示未应用更改", () => {
    const created = createHarness();
    currentScope = created.scope;
    const { state } = created.harness;

    state.handleIdentifierFieldChange("conversation_key");
    expect(state.filtersDirty.value).toBe(true);
    state.handleIdentifierFieldChange("request_id");
    expect(state.filtersDirty.value).toBe(false);
  });

  it.each(["created_from", "created_to"] as const)(
    "自定义时间的 %s 修改 1 毫秒仍会提示未应用更改，刷新不覆盖草稿",
    async (key) => {
      const from = NOW - 60 * 60 * 1000;
      const created = createHarness({ range: "custom", from: String(from), to: String(NOW) });
      currentScope = created.scope;
      const { state } = created.harness;
      const original = state.appliedFilters[key]!.getTime();
      expect(state.filtersDirty.value).toBe(false);

      state.draftFilters[key] = new Date(original + 1);
      expect(state.filtersDirty.value).toBe(true);
      await state.refresh();
      expect(state.filtersDirty.value).toBe(true);
      expect(state.appliedFilters[key]?.getTime()).toBe(original);
      expect(state.draftFilters[key]?.getTime()).toBe(original + 1);

      state.draftFilters[key] = new Date(original);
      expect(state.filtersDirty.value).toBe(false);
    }
  );

  it("初始化时从 URL 恢复页码、preset、快捷标识字段与筛选（刷新可回放）", () => {
    const created = createHarness({
      page: "4",
      size: "100",
      range: "24h",
      field: "conversation_key",
      model: "gpt-5",
      request_status: "failed"
    });
    currentScope = created.scope;
    const { state } = created.harness;
    expect(state.page.value).toBe(4);
    expect(state.pageSize.value).toBe(100);
    expect(state.appliedTimePreset.value).toBe("24h");
    expect(state.appliedIdentifierField.value).toBe("conversation_key");
    expect(state.appliedFilters.model).toBe("gpt-5");
    expect(state.appliedFilters.request_status).toBe("failed");
    expect(state.draftFilters.model).toBe("gpt-5");
  });

  it("浏览器前进/后退（route query 外部变化）恢复筛选并触发加载", async () => {
    const created = createHarness({ page: "2", model: "gpt-5" });
    currentScope = created.scope;
    const { state, routeQuery, applyFilters, writeQuery } = created.harness;
    applyFilters.mockClear();

    routeQuery.value = { page: "3", size: "50", model: "claude" };
    await nextTick();
    await nextTick();

    expect(state.page.value).toBe(3);
    expect(state.pageSize.value).toBe(50);
    expect(state.appliedFilters.model).toBe("claude");
    expect(state.draftFilters.model).toBe("claude");
    expect(applyFilters).toHaveBeenCalledTimes(1);
    expect(writeQuery).not.toHaveBeenCalled();
  });

  it("提交筛选：加载成功后才写 URL，URL 只包含可分享状态", async () => {
    const created = createHarness();
    currentScope = created.scope;
    const { state, applyFilters, writeQuery } = created.harness;

    state.draftFilters.model = "gpt-5";
    state.draftFilters.status_code = "500";
    state.draftTimePreset.value = "1h";
    const ok = await state.submit(1);

    expect(ok).toBe(true);
    expect(applyFilters).toHaveBeenCalledTimes(1);
    expect(state.appliedFilters.model).toBe("gpt-5");
    expect(writeQuery).toHaveBeenCalledTimes(1);
    const query = writeQuery.mock.calls[0][0];
    expect(query).toEqual(toLogsQuery(state.snapshot()));
    expect(query.range).toBe("1h");
    expect(query.model).toBe("gpt-5");
    expect(query.page).toBeUndefined();
  });

  it("加载失败回滚已应用筛选，且不改 URL（旧列表数据保持）", async () => {
    const created = createHarness({ model: "gpt-5" });
    currentScope = created.scope;
    const { state, applyFilters, writeQuery } = created.harness;
    applyFilters.mockResolvedValueOnce(false);

    state.draftFilters.model = "claude";
    const ok = await state.submit(1);

    expect(ok).toBe(false);
    expect(state.appliedFilters.model).toBe("gpt-5");
    expect(state.draftFilters.model).toBe("claude");
    expect(state.page.value).toBe(1);
    expect(writeQuery).not.toHaveBeenCalled();
  });

  it("自定义时间范围非法时拒绝提交", async () => {
    const created = createHarness();
    currentScope = created.scope;
    const { state, applyFilters } = created.harness;
    state.draftTimePreset.value = "custom";
    state.draftFilters.created_from = new Date(2000);
    state.draftFilters.created_to = new Date(1000);
    expect(await state.submit(1)).toBe(false);
    expect(applyFilters).not.toHaveBeenCalled();
  });

  it("翻页与改页大小会带上新页码加载并同步 URL", async () => {
    const created = createHarness({ page: "2", size: "50" });
    currentScope = created.scope;
    const { state, applyFilters, writeQuery } = created.harness;

    await state.handlePageChange(5);
    expect(applyFilters).toHaveBeenLastCalledWith(expect.objectContaining({ page: 5 }));
    expect(writeQuery).toHaveBeenLastCalledWith(expect.objectContaining({ page: "5" }));

    await state.handlePageSizeChange(200);
    expect(applyFilters).toHaveBeenLastCalledWith(expect.objectContaining({ page: 1, pageSize: 200 }));
    expect(state.page.value).toBe(1);
  });

  it("清除已应用 chip 会重置到第 1 页并同步 URL", async () => {
    const created = createHarness({ page: "3", model: "gpt-5", request_id: "req-1" });
    currentScope = created.scope;
    const { state, applyFilters } = created.harness;

    await state.clearAppliedChip("model");
    expect(state.appliedFilters.model).toBe("");
    expect(state.appliedFilters.request_id).toBe("req-1");
    expect(applyFilters).toHaveBeenLastCalledWith(expect.objectContaining({ page: 1 }));
  });

  it("重置恢复默认筛选与默认时间范围", async () => {
    const created = createHarness({ model: "gpt-5", range: "7d" });
    currentScope = created.scope;
    const { state, applyFilters } = created.harness;

    await state.reset();
    expect(state.appliedFilters.model).toBe("");
    expect(state.appliedTimePreset.value).toBe("default");
    expect(state.appliedFilters.created_from?.getTime()).toBe(NOW - 3 * 60 * 60 * 1000);
    expect(applyFilters).toHaveBeenCalledTimes(1);
  });

  it("取消勾选快捷标识字段时清空旧字段草稿值", () => {
    const created = createHarness();
    currentScope = created.scope;
    const { state } = created.harness;

    state.draftFilters.request_id = "req-1";
    state.handleIdentifierFieldChange("conversation_key");
    expect(state.draftFilters.request_id).toBe("");
    expect(state.draftIdentifierField.value).toBe("conversation_key");
  });

  it("连续翻页：被取代的中间页不提交 URL，最后失败回滚到最后成功快照", async () => {
    const created = createHarness({ page: "1" });
    currentScope = created.scope;
    const { state, applyFilters, writeQuery } = created.harness;
    const secondPage = deferred<boolean>();
    const thirdPage = deferred<boolean>();
    applyFilters.mockReturnValueOnce(secondPage.promise).mockReturnValueOnce(thirdPage.promise);

    const page2 = state.handlePageChange(2);
    const page3 = state.handlePageChange(3);
    expect(applyFilters).toHaveBeenCalledTimes(2);

    // 第 2 页被数据层取消（返回 true），但已被第 3 页取代：不得提交 URL。
    secondPage.resolve(true);
    await expect(page2).resolves.toBe(true);
    expect(writeQuery).not.toHaveBeenCalled();
    expect(state.page.value).toBe(3);

    // 第 3 页失败：回滚到最后一次成功快照（第 1 页），URL 不变。
    thirdPage.resolve(false);
    await expect(page3).resolves.toBe(false);
    expect(state.page.value).toBe(1);
    expect(writeQuery).not.toHaveBeenCalled();
  });

  it("连续翻页：成功后失败回滚到最后一次成功页，而不是中间页", async () => {
    const created = createHarness({ page: "1" });
    currentScope = created.scope;
    const { state, applyFilters, writeQuery } = created.harness;
    const secondPage = deferred<boolean>();
    const thirdPage = deferred<boolean>();
    applyFilters.mockReturnValueOnce(secondPage.promise).mockReturnValueOnce(thirdPage.promise);

    const page2 = state.handlePageChange(2);
    secondPage.resolve(true);
    await expect(page2).resolves.toBe(true);
    expect(state.page.value).toBe(2);
    expect(writeQuery).toHaveBeenLastCalledWith(expect.objectContaining({ page: "2" }));

    const page3 = state.handlePageChange(3);
    thirdPage.resolve(false);
    await expect(page3).resolves.toBe(false);
    expect(state.page.value).toBe(2);
    expect(writeQuery).toHaveBeenCalledTimes(1);
  });
});

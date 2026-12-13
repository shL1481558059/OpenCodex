import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { effectScope, nextTick, ref, type EffectScope } from "vue";
import { CHANNEL_COLUMNS_STORAGE_KEY, DEFAULT_CHANNEL_COLUMN_KEYS } from "../state/channelColumns";
import { useChannelColumns } from "./useChannelColumns";

const scopes: EffectScope[] = [];
beforeEach(() => localStorage.clear());
afterEach(() => {
  scopes.splice(0).forEach(scope => scope.stop());
  vi.restoreAllMocks();
  localStorage.clear();
});

function createColumns() {
  const scope = effectScope();
  scopes.push(scope);
  const options = { isSuperadmin: ref(true), isSmallDesktop: ref(false) };
  const columns = scope.run(() => useChannelColumns(options))!;
  return { ...columns, options, scope };
}

describe("useChannelColumns", () => {
  it("无设置使用独立默认数组，初始化不写回存储", () => {
    const write = vi.spyOn(Storage.prototype, "setItem");
    const first = createColumns();
    const second = createColumns();
    expect(first.visibleChannelColumnKeys.value).toEqual(DEFAULT_CHANNEL_COLUMN_KEYS);
    expect(first.visibleChannelColumnKeys.value).not.toBe(second.visibleChannelColumnKeys.value);
    expect(write).not.toHaveBeenCalled();
  });

  it.each([
    [],
    ["name", "legacy"],
    ["name", null, 12, { legacy: true }],
  ].map(saved => ({ saved })))("保留原合法数组，不筛掉历史项：$saved", ({ saved }) => {
    localStorage.setItem(CHANNEL_COLUMNS_STORAGE_KEY, JSON.stringify(saved));
    const columns = createColumns();
    expect(columns.visibleChannelColumnKeys.value).toEqual(saved);
    expect(columns.isColumnVisible("name")).toBe(saved.includes("name"));
  });

  it.each(["{", "null", "{}", '"name"'])("非数组或坏 JSON 继续使用默认列，不自动修复：%s", saved => {
    localStorage.setItem(CHANNEL_COLUMNS_STORAGE_KEY, saved);
    const columns = createColumns();
    expect(columns.visibleChannelColumnKeys.value).toEqual(DEFAULT_CHANNEL_COLUMN_KEYS);
    expect(localStorage.getItem(CHANNEL_COLUMNS_STORAGE_KEY)).toBe(saved);
  });

  it("读取失败保持默认列，并且不补写设置", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => { throw new Error("read failed"); });
    const write = vi.spyOn(Storage.prototype, "setItem");
    expect(createColumns().visibleChannelColumnKeys.value).toEqual(DEFAULT_CHANNEL_COLUMN_KEYS);
    expect(write).not.toHaveBeenCalled();
  });

  it("替换和深层修改仍写入同一 key，恢复默认使用新数组", async () => {
    const columns = createColumns();
    columns.visibleChannelColumnKeys.value = ["name"];
    await nextTick();
    expect(localStorage.getItem(CHANNEL_COLUMNS_STORAGE_KEY)).toBe('["name"]');
    columns.visibleChannelColumnKeys.value.push("baseurl");
    await nextTick();
    expect(localStorage.getItem(CHANNEL_COLUMNS_STORAGE_KEY)).toBe('["name","baseurl"]');
    const previous = columns.visibleChannelColumnKeys.value;
    columns.resetChannelColumns();
    await nextTick();
    expect(columns.visibleChannelColumnKeys.value).toEqual(DEFAULT_CHANNEL_COLUMN_KEYS);
    expect(columns.visibleChannelColumnKeys.value).not.toBe(previous);
    expect(JSON.parse(localStorage.getItem(CHANNEL_COLUMNS_STORAGE_KEY)!)).toEqual(DEFAULT_CHANNEL_COLUMN_KEYS);
  });

  it("权限和宽度变化只改变呈现，不改变保存选择", async () => {
    const columns = createColumns();
    const write = vi.spyOn(Storage.prototype, "setItem");
    expect(columns.availableChannelColumns.value.some(column => column.key === "owner_username")).toBe(true);
    columns.options.isSuperadmin.value = false;
    columns.options.isSmallDesktop.value = true;
    await nextTick();
    expect(columns.availableChannelColumns.value.some(column => column.key === "owner_username")).toBe(false);
    expect(columns.isColumnVisible("owner_username")).toBe(false);
    expect(columns.isColumnVisible("name")).toBe(true);
    columns.options.isSmallDesktop.value = false;
    expect(columns.isColumnVisible("owner_username")).toBe(true);
    expect(columns.visibleChannelColumnKeys.value).toEqual(DEFAULT_CHANNEL_COLUMN_KEYS);
    expect(write).not.toHaveBeenCalled();
  });

  it("原存储写失败不回滚当前选择，也不冒泡到 Vue watcher", async () => {
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => { throw new Error("write failed"); });
    const columns = createColumns();
    columns.visibleChannelColumnKeys.value = ["name"];
    await expect(nextTick()).resolves.toBeUndefined();
    expect(columns.visibleChannelColumnKeys.value).toEqual(["name"]);
    expect(columns.isColumnVisible("name")).toBe(true);
    expect(columns.isColumnVisible("baseurl")).toBe(false);
  });

  it("离开所属 scope 后停止写回", async () => {
    const columns = createColumns();
    const write = vi.spyOn(Storage.prototype, "setItem");
    columns.scope.stop();
    columns.visibleChannelColumnKeys.value = ["name"];
    await nextTick();
    expect(write).not.toHaveBeenCalled();
  });
});

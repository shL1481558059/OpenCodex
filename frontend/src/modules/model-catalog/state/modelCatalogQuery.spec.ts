import { describe, expect, it } from "vitest";
import {
  MODEL_CATALOG_DEFAULT_PAGE_SIZE,
  MODEL_CATALOG_PROVIDER_ALL,
  buildModelCatalogRouteQuery,
  buildModelInfoListParams,
  clampModelCatalogPage,
  createModelCatalogQueryState,
  modelCatalogPageCount,
  paginateModels,
  parseEnabledParam,
  parseModelCatalogQuery,
  parsePageParam,
  parsePageSizeParam,
  pickModelCatalogQuery,
  sameModelCatalogQuery,
  sameModelCatalogQueryState,
  toModelCatalogQuery,
} from "./modelCatalogQuery";

describe("parseModelCatalogQuery", () => {
  it("空 query 使用默认视图状态", () => {
    expect(parseModelCatalogQuery({})).toEqual({
      provider: MODEL_CATALOG_PROVIDER_ALL,
      query: "",
      enabled: null,
      page: 1,
      pageSize: MODEL_CATALOG_DEFAULT_PAGE_SIZE,
    });
    expect(parseModelCatalogQuery(null)).toEqual(createModelCatalogQueryState());
  });

  it("恢复合法的页码、每页数量、供应商、搜索与状态", () => {
    expect(
      parseModelCatalogQuery({
        provider: "openai",
        query: "  gpt-4  ",
        enabled: "false",
        page: "3",
        pageSize: "50",
      }),
    ).toEqual({ provider: "openai", query: "gpt-4", enabled: false, page: 3, pageSize: 50 });
  });

  it("非法值回退默认值", () => {
    expect(parsePageParam("abc")).toBe(1);
    expect(parsePageParam("0")).toBe(1);
    expect(parsePageParam("-2")).toBe(1);
    expect(parsePageParam("2.5")).toBe(1);
    expect(parsePageSizeParam("30")).toBe(MODEL_CATALOG_DEFAULT_PAGE_SIZE);
    expect(parsePageSizeParam("100")).toBe(100);
    expect(parseEnabledParam("1")).toBeNull();
    expect(parseEnabledParam("")).toBeNull();
    expect(parseModelCatalogQuery({ provider: "  ", query: "   " })).toMatchObject({
      provider: MODEL_CATALOG_PROVIDER_ALL,
      query: "",
    });
  });

  it("数组参数取第一个非空值", () => {
    expect(
      parseModelCatalogQuery({ provider: [null, "anthropic"], page: ["2", "5"], enabled: ["true"] }),
    ).toMatchObject({ provider: "anthropic", page: 2, enabled: true });
  });
});

describe("toModelCatalogQuery", () => {
  it("默认值不写入 URL", () => {
    expect(toModelCatalogQuery(createModelCatalogQueryState())).toEqual({});
  });

  it("非默认值序列化为字符串", () => {
    expect(
      toModelCatalogQuery({
        provider: "openai",
        query: "gpt",
        enabled: true,
        page: 4,
        pageSize: 100,
      }),
    ).toEqual({ provider: "openai", query: "gpt", enabled: "true", page: "4", pageSize: "100" });
  });

  it("解析与序列化可往返", () => {
    const raw = { provider: "anthropic", query: "claude", enabled: "false", page: "2", pageSize: "50" };
    expect(toModelCatalogQuery(parseModelCatalogQuery(raw))).toEqual(raw);
    expect(pickModelCatalogQuery(raw)).toEqual(raw);
  });

  it("忽略与视图状态无关的 query 键", () => {
    expect(pickModelCatalogQuery({ provider: "openai", foo: "bar" })).toEqual({ provider: "openai" });
  });
});

describe("路由 query 合并与比较", () => {
  it("保留非模型目录参数并覆盖目录参数", () => {
    expect(
      buildModelCatalogRouteQuery(
        { tab: "basic", provider: "openai", page: "9", enabled: null },
        { provider: "all", query: "", enabled: null, page: 1, pageSize: 25 },
      ),
    ).toEqual({ tab: "basic" });
  });

  it("sameModelCatalogQuery 忽略键顺序", () => {
    expect(sameModelCatalogQuery({ a: "1", b: "2" }, { b: "2", a: "1" })).toBe(true);
    expect(sameModelCatalogQuery({ a: "1" }, { a: "2" })).toBe(false);
    expect(sameModelCatalogQuery({ a: "1" }, { a: "1", b: "2" })).toBe(false);
  });

  it("sameModelCatalogQueryState 比较全部字段", () => {
    const state = createModelCatalogQueryState({ provider: "openai", page: 2 });
    expect(sameModelCatalogQueryState(state, { ...state })).toBe(true);
    expect(sameModelCatalogQueryState(state, { ...state, page: 3 })).toBe(false);
  });
});

describe("列表请求参数", () => {
  it("空条件不下发任何参数", () => {
    expect(buildModelInfoListParams({ query: "  ", provider: "all", enabled: null })).toEqual({});
  });

  it("启用/停用筛选保留布尔值", () => {
    expect(buildModelInfoListParams({ query: "gpt", provider: "openai", enabled: false })).toEqual({
      query: "gpt",
      provider: "openai",
      enabled: false,
    });
  });
});

describe("分页", () => {
  it("计算总页数并收敛越界页码", () => {
    expect(modelCatalogPageCount(0, 25)).toBe(1);
    expect(modelCatalogPageCount(60, 25)).toBe(3);
    expect(clampModelCatalogPage(9, 60, 25)).toBe(3);
    expect(clampModelCatalogPage(0, 60, 25)).toBe(1);
    expect(clampModelCatalogPage(2, 60, 25)).toBe(2);
  });

  it("按页切片", () => {
    const items = Array.from({ length: 60 }, (_, index) => index);
    expect(paginateModels(items, 1, 25)).toEqual(items.slice(0, 25));
    expect(paginateModels(items, 3, 25)).toEqual(items.slice(50, 60));
    expect(paginateModels(items, 4, 25)).toEqual([]);
  });
});

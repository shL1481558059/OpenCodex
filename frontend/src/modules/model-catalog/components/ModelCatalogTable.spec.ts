import { afterEach, describe, expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElButton, ElCheckbox, ElPagination, ElPopconfirm, ElTable, ElTableColumn } from "element-plus";
import type { ModelInfo } from "../api/modelCatalog";
import ModelCatalogTable from "./ModelCatalogTable.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

function model(id: string, enabled: boolean): ModelInfo {
  return {
    id, enabled, provider_code: "openai", provider_name: "OpenAI", model_key: `model-${id}`,
    display_name: `Model ${id}`, match_type: "exact", match_pattern: `model-${id}`,
    match_patterns: [`model-${id}`], catalog: {}, capabilities: {}, source: "manual",
    pricing: { currency: "USD", enabled: true, time_zone: "", off_peak_windows: [],
      rules: ["input", "output", "cache_write", "cache_read"].map((billing_item, index) => ({
        billing_item, billing_mode: "per_request", unit_price: index + 1, tiers: [], off_peak_enabled: false,
        off_peak_unit_price: 0, off_peak_tiers: [], enabled: true,
      })) },
  };
}

async function render(overrides = {}) {
  const rows = reactive([model("one", false), model("two", true)]);
  const selection = reactive(["one"]);
  const wrapper = mount(ModelCatalogTable, {
    attachTo: document.body,
    props: { pagedModels: rows, modelsLoading: false, selection, selectedAll: false,
      isMobile: false, total: 52, page: 3, pageSize: 25, ...overrides },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, rows, selection };
}

describe("ModelCatalogTable", () => {
  it("借用原行/选择和全部列配置，固定操作列与 row-key 保持", async () => {
    const { wrapper, rows, selection } = await render();
    expect(wrapper.props("pagedModels")).toBe(rows);
    expect(wrapper.props("selection")).toBe(selection);
    const table = wrapper.findComponent(ElTable);
    expect(table.props("data")).toBe(rows);
    expect(table.props("rowKey")).toBe("id");
    expect(table.props("emptyText")).toBe("暂无模型信息");
    const columns = wrapper.findAllComponents(ElTableColumn);
    expect(columns.slice(1).map(column => column.props("label"))).toEqual([
      "供应商", "模型", "名称", "匹配", "输入", "输出", "缓存写", "缓存读", "状态", "来源", "操作",
    ]);
    expect(columns[0].props("width")).toBe("48");
    expect(columns.at(-1)!.props("fixed")).toBe("right");
    expect(columns.at(-1)!.props("width")).toBe("280");
    expect(wrapper.text()).toContain("1 / 次");
    expect(wrapper.text()).toContain("4 / 次");
    expect(wrapper.text()).toContain("精确");
  });

  it("选择/全选发出原行与原值，不自行改写数组", async () => {
    const { wrapper, rows, selection } = await render();
    const checkboxes = wrapper.findAllComponents(ElCheckbox);
    const header = checkboxes.find(checkbox => checkbox.element.closest("thead"))!;
    expect(header.props("indeterminate")).toBe(true);
    header.vm.$emit("change", true);
    const body = checkboxes.filter(checkbox => checkbox.element.closest("tbody"));
    expect(body[0].props("modelValue")).toBe(true);
    body[0].vm.$emit("change", false);
    expect(wrapper.emitted("select-all")).toEqual([[]]);
    expect(wrapper.emitted("select-model")![0][0]).toBe(rows[0]);
    expect(wrapper.emitted("select-model")![0][1]).toBe(false);
    expect(selection).toEqual(["one"]);
  });

  it("编辑/复制/移除保留原行和确认文案，不触发 API", async () => {
    const { wrapper, rows } = await render();
    const buttons = wrapper.findAllComponents(ElButton);
    await buttons.find(button => button.text() === "编辑")!.trigger("click");
    await buttons.find(button => button.text() === "复制")!.trigger("click");
    const confirmations = wrapper.findAllComponents(ElPopconfirm);
    expect(confirmations[0].props("title")).toBe("删除模型 model-one？删除后不可恢复");
    expect(confirmations[1].props("title")).toBe("停用模型 model-two？");
    confirmations[0].vm.$emit("confirm");
    expect(wrapper.emitted("edit")![0][0]).toBe(rows[0]);
    expect(wrapper.emitted("copy")![0][0]).toBe(rows[0]);
    expect(wrapper.emitted("remove")![0][0]).toBe(rows[0]);
  });

  it("分页只是两项 model，保留全量 total/尺寸/页大小，移动布局不改行", async () => {
    const { wrapper, rows } = await render();
    const pagination = wrapper.findComponent(ElPagination);
    expect(pagination.props("total")).toBe(52);
    expect(pagination.props("pageSizes")).toEqual([25, 50, 100]);
    pagination.vm.$emit("update:current-page", 2);
    pagination.vm.$emit("update:page-size", 50);
    expect(wrapper.emitted("update:page")).toEqual([[2]]);
    expect(wrapper.emitted("update:pageSize")).toEqual([[50]]);
    await wrapper.setProps({ isMobile: true });
    expect(wrapper.findComponent(ElTable).exists()).toBe(false);
    expect(wrapper.findAll(".model-card")).toHaveLength(2);
    expect(wrapper.text()).toContain("共 52 项");
    expect(wrapper.findComponent(ElPagination).props("pagerCount")).toBe(5);
    expect(wrapper.props("pagedModels")).toBe(rows);
    expect(wrapper.text()).toContain("model-one");
    expect(wrapper.text()).toContain("4 / 次");
  });

  it("移动空态只在加载结束显示，不生成默认模型", async () => {
    const { wrapper } = await render({ isMobile: true, pagedModels: [], selection: [], total: 0, page: 1 });
    expect(wrapper.text()).toContain("暂无模型信息");
    await wrapper.setProps({ modelsLoading: true });
    expect(wrapper.findAll(".model-card")).toHaveLength(0);
    expect(wrapper.text()).not.toContain("暂无模型信息");
  });
});

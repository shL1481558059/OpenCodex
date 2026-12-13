import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElAlert, ElButton, ElCheckbox, ElDialog, ElTag } from "element-plus";
import type { ModelCatalogImportResult } from "../api/modelCatalog";
import { createImportFlowState } from "../state/modelCatalogImportFlow";
import ModelCatalogImportDialog from "./ModelCatalogImportDialog.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

function result(): ModelCatalogImportResult {
  return {
    dry_run: true, providers: { created: 1, updated: 0, unchanged: 2 },
    models: { created: 21, updated: 23, unchanged: 0 }, skipped: 22,
    created_model_keys: Array.from({ length: 21 }, (_unused, index) => `new-${index}`),
    skipped_model_keys: Array.from({ length: 22 }, (_unused, index) => `skipped-${index}`),
    overwritten_model_keys: Array.from({ length: 23 }, (_unused, index) => `overwrite-${index}`),
    pricing_deleted: 0, error_count: 0, errors: [],
  };
}

async function render(overrides = {}) {
  const state = reactive(createImportFlowState());
  state.phase = "preview";
  state.origin = "sync";
  state.dryRun = result();
  const beforeClose = vi.fn();
  const wrapper = mount(ModelCatalogImportDialog, {
    attachTo: document.body,
    props: {
      modelValue: true, syncOverwrite: false, catalogImportState: state, catalogDialogTitle: "同步最新模型",
      isMobile: false, catalogImportBusy: false, catalogSyncing: false, catalogExporting: false,
      catalogImporting: false, beforeClose, ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, state, beforeClose };
}

describe("ModelCatalogImportDialog", () => {
  it("保持标题/尺寸/全屏和原状态/关闭函数，不复制预览", async () => {
    const { wrapper, state, beforeClose } = await render();
    const dialog = wrapper.findComponent(ElDialog);
    expect(wrapper.props("catalogImportState")).toBe(state);
    expect(dialog.props("title")).toBe("同步最新模型");
    expect(dialog.props("width")).toBe("620px");
    expect(dialog.props("beforeClose")).toBe(beforeClose);
    await wrapper.setProps({ isMobile: true });
    expect(dialog.props("fullscreen")).toBe(true);
    expect(dialog.props("width")).toBeUndefined();
  });

  it("预览统计/新增/跳过键保留顺序、20 条上限和原计数", async () => {
    const { wrapper, state } = await render();
    expect(wrapper.text()).toContain("预检通过，等待确认");
    expect(wrapper.text()).toContain("新增 21");
    const sections = wrapper.findAll(".catalog-import-key-section");
    expect(sections).toHaveLength(2);
    expect(sections[0].findAllComponents(ElTag)).toHaveLength(20);
    expect(sections[0].text()).toContain("等 21 条");
    expect(sections[1].findAllComponents(ElTag)).toHaveLength(20);
    expect(sections[1].text()).toContain("等 22 条");
    state.origin = "file";
    await flushPromises();
    expect(wrapper.find(".catalog-import-keys").exists()).toBe(false);
  });

  it("覆盖保持显式确认、原键列表与导出命令", async () => {
    const { wrapper, state } = await render();
    state.origin = "overwrite";
    await flushPromises();
    const buttons = () => wrapper.findAllComponents(ElButton);
    expect(wrapper.text()).toContain("覆盖已有模型");
    expect(wrapper.text()).toContain("等 23 条");
    expect(buttons().find(button => button.text() === "确认导入")!.props("disabled")).toBe(true);
    wrapper.findComponent(ElCheckbox).vm.$emit("update:modelValue", true);
    await flushPromises();
    expect(state.overwriteConfirmed).toBe(true);
    expect(buttons().find(button => button.text() === "确认导入")!.props("disabled")).toBe(false);
    await buttons().find(button => button.text() === "先导出当前目录")!.trigger("click");
    expect(wrapper.emitted("export")).toEqual([[]]);
  });

  it("同步确认 model 和开始命令不自行推进 reducer", async () => {
    const { wrapper, state } = await render();
    state.phase = "confirm";
    await flushPromises();
    wrapper.findComponent(ElCheckbox).vm.$emit("update:modelValue", true);
    await flushPromises();
    expect(wrapper.emitted("update:syncOverwrite")).toEqual([[true]]);
    expect(wrapper.text()).toContain("覆盖模式");
    await wrapper.findAllComponents(ElButton).find(button => button.text() === "开始同步")!.trigger("click");
    expect(wrapper.emitted("begin-sync")).toEqual([[]]);
    expect(state.phase).toBe("confirm");
  });

  it("取消/确认/完成仅发命令，原生 close 不重复发关闭命令", async () => {
    const { wrapper, state } = await render();
    const buttons = () => wrapper.findAllComponents(ElButton);
    await buttons().find(button => button.text() === "确认导入")!.trigger("click");
    await buttons().find(button => button.text() === "取消")!.trigger("click");
    expect(wrapper.emitted("confirm")).toEqual([[]]);
    expect(wrapper.emitted("close")).toEqual([[]]);
    wrapper.findComponent(ElDialog).vm.$emit("close");
    expect(wrapper.emitted("close")).toEqual([[]]);
    expect(state.phase).toBe("preview");
    state.phase = "done";
    await flushPromises();
    await buttons().find(button => button.text() === "完成")!.trigger("click");
    expect(wrapper.emitted("close")).toEqual([[], []]);
    expect(wrapper.props("modelValue")).toBe(true);
  });

  it("busy/加载/错误分支保持原禁用和 fallback", async () => {
    const { wrapper, state } = await render({ catalogImportBusy: true, catalogImporting: true });
    const buttons = wrapper.findAllComponents(ElButton);
    expect(buttons.find(button => button.text() === "取消")!.props("disabled")).toBe(true);
    expect(buttons.find(button => button.text() === "确认导入")!.props("loading")).toBe(true);
    state.phase = "loading";
    await flushPromises();
    expect(wrapper.find(".catalog-import-loading").attributes("element-loading-text")).toBe("正在拉取远端目录…");
    state.phase = "error";
    state.errors = ["preview failed"];
    await flushPromises();
    expect(wrapper.findComponent(ElAlert).props("description")).toBe("preview failed");
    state.errors = [];
    await flushPromises();
    expect(wrapper.findComponent(ElAlert).props("description")).toBe("请检查文件后重试");
  });
});

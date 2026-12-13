import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElButton, ElDialog } from "element-plus";
import ModelEditorForm from "@/modules/model-catalog/components/ModelEditorForm.vue";
import { createModelEditorDraft } from "@/modules/model-catalog/state/modelEditorState.js";
import ChannelPricingEditorDialog from "./ChannelPricingEditorDialog.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const draft = reactive(createModelEditorDraft());
  const providers = [{ code: "openai", name: "OpenAI" }];
  const beforeClose = vi.fn();
  const wrapper = mount(ChannelPricingEditorDialog, {
    attachTo: document.body,
    props: {
      modelValue: true, catalogText: "{}", title: "编辑模型信息 - gpt-4o", isMobile: false,
      draft, providers, beforeClose, saving: false, ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, draft, providers, beforeClose };
}

describe("ChannelPricingEditorDialog", () => {
  it("共享编辑器使用原草稿、供应商和 channel 模式，保持尺寸/挂载/关闭回调", async () => {
    const { wrapper, draft, providers, beforeClose } = await render();
    const form = wrapper.findComponent(ModelEditorForm);
    expect(form.props("draft")).toBe(draft);
    expect(form.props("providers")).toEqual(providers);
    expect(form.props("channel")).toBe(true);
    const dialog = wrapper.findComponent(ElDialog);
    expect(dialog.props("appendToBody")).toBe(true);
    expect(dialog.props("width")).toBe("880px");
    expect(dialog.props("beforeClose")).toBe(beforeClose);
    await wrapper.setProps({ isMobile: true });
    expect(dialog.props("fullscreen")).toBe(true);
    expect(form.props("isMobile")).toBe(true);
  });

  it("Catalog 模型转发原文，不创建第二草稿", async () => {
    const { wrapper, draft } = await render();
    wrapper.findComponent(ModelEditorForm).vm.$emit("update:catalogText", '{"context_window":64000}');
    expect(wrapper.emitted("update:catalogText")).toEqual([['{"context_window":64000}']]);
    expect(wrapper.props("draft")).toBe(draft);
  });

  it("取消与保存只发出动作，提交 loading 保持", async () => {
    const { wrapper } = await render({ saving: true });
    const buttons = () => wrapper.findAllComponents(ElButton);
    expect(buttons().find(button => button.text() === "保存")!.props("loading")).toBe(true);
    await wrapper.setProps({ saving: false });
    await buttons().find(button => button.text() === "保存")!.trigger("click");
    await buttons().find(button => button.text() === "取消")!.trigger("click");
    expect(wrapper.emitted("save")).toEqual([[]]);
    expect(wrapper.emitted("cancel")).toEqual([[]]);
    expect(wrapper.emitted("update:modelValue")).toBeUndefined();
  });
});

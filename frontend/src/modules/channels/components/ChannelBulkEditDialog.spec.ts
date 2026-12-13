import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElButton, ElCheckbox, ElDialog, ElInput, ElInputNumber, ElSwitch } from "element-plus";
import { createBulkEditDraft, createBulkEditFields, isBulkEditDirty } from "../state/channelBulkEdit";
import ChannelBulkEditDialog from "./ChannelBulkEditDialog.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const fields = reactive(createBulkEditFields());
  const draft = reactive(createBulkEditDraft());
  const beforeClose = vi.fn();
  const wrapper = mount(ChannelBulkEditDialog, {
    attachTo: document.body,
    props: {
      modelValue: true, isMobile: false, selectedCount: 2, selectedChannelsContainImages: false,
      bulkEditFields: fields, bulkEditDraft: draft, bulkEditSaving: false, beforeClose, ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, fields, draft, beforeClose };
}

describe("ChannelBulkEditDialog", () => {
  it("原尺寸、选中计数、全屏和关闭回调保持", async () => {
    const { wrapper, beforeClose } = await render();
    const dialog = wrapper.findComponent(ElDialog);
    expect(dialog.props("width")).toBe("640px");
    expect(dialog.props("beforeClose")).toBe(beforeClose);
    expect(wrapper.text()).toContain("将修改 2 个渠道");
    await wrapper.setProps({ isMobile: true });
    expect(dialog.props("fullscreen")).toBe(true);
  });

  it("未勾选字段禁用，勾选和输入写回原对象并保留原值", async () => {
    const { wrapper, fields, draft } = await render();
    expect(wrapper.findComponent(ElInput).props("disabled")).toBe(true);
    expect(wrapper.findComponent(ElSwitch).props("disabled")).toBe(true);
    expect(wrapper.findAllComponents(ElInputNumber).every(input => input.props("disabled"))).toBe(true);
    wrapper.findAllComponents(ElCheckbox)[0].vm.$emit("update:modelValue", true);
    await flushPromises();
    await wrapper.findComponent(ElInput).find("input").setValue(" team ");
    fields.priority = true;
    wrapper.findAllComponents(ElInputNumber)[0].vm.$emit("update:modelValue", 9);
    expect(fields.group_name).toBe(true);
    expect(draft.group_name).toBe(" team ");
    expect(draft.priority).toBe(9);
    expect(isBulkEditDirty(fields)).toBe(true);
    expect(wrapper.props("bulkEditFields")).toBe(fields);
    expect(wrapper.props("bulkEditDraft")).toBe(draft);
  });

  it("包含图片渠道时重试字段和输入一直禁用", async () => {
    const { wrapper, fields } = await render({ selectedChannelsContainImages: true });
    const retry = wrapper.findAllComponents(ElCheckbox).find(checkbox => checkbox.text() === "重试次数")!;
    const input = wrapper.findAllComponents(ElInputNumber)[3];
    expect(retry.props("disabled")).toBe(true);
    expect(input.props("disabled")).toBe(true);
    fields.retry_count = true;
    await flushPromises();
    expect(input.props("disabled")).toBe(true);
  });

  it("提交与取消只发出命令，保存 loading 不增加关闭策略", async () => {
    const { wrapper } = await render({ bulkEditSaving: true });
    const buttons = () => wrapper.findAllComponents(ElButton);
    expect(buttons().find(button => button.text() === "应用修改")!.props("loading")).toBe(true);
    await wrapper.setProps({ bulkEditSaving: false });
    await buttons().find(button => button.text() === "应用修改")!.trigger("click");
    await buttons().find(button => button.text() === "取消")!.trigger("click");
    expect(wrapper.emitted("apply")).toEqual([[]]);
    expect(wrapper.emitted("cancel")).toEqual([[]]);
    expect(wrapper.emitted("update:modelValue")).toBeUndefined();
  });
});

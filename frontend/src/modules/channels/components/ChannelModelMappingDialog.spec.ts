import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ElementPlus, { ElButton, ElDialog, ElInput } from "element-plus";
import ChannelModelMappingDialog from "./ChannelModelMappingDialog.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const beforeClose = vi.fn();
  const wrapper = mount(ChannelModelMappingDialog, {
    attachTo: document.body,
    props: {
      modelValue: true, text: "mapped,upstream", isMobile: false, beforeClose, ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, beforeClose };
}

describe("ChannelModelMappingDialog", () => {
  it("标题/尺寸/全屏和 before-close 保持原绑定", async () => {
    const { wrapper, beforeClose } = await render();
    const dialog = wrapper.findComponent(ElDialog);
    expect(dialog.props("title")).toBe("批量编辑模型映射");
    expect(dialog.props("width")).toBe("640px");
    expect(dialog.props("beforeClose")).toBe(beforeClose);
    expect(wrapper.findComponent(ElInput).props("rows")).toBe(16);
    await wrapper.setProps({ isMobile: true });
    expect(dialog.props("fullscreen")).toBe(true);
  });

  it("文本模型原样发出，不自行解析或改写", async () => {
    const { wrapper } = await render();
    await wrapper.find("textarea").setValue(" request ,upstream,extra\nbad");
    expect(wrapper.emitted("update:text")).toEqual([[" request ,upstream,extra\nbad"]]);
  });

  it("取消和确定只发出原命令，关闭策略由父状态决定", async () => {
    const { wrapper } = await render();
    const buttons = wrapper.findAllComponents(ElButton);
    await buttons.find(button => button.text() === "取消")!.trigger("click");
    await buttons.find(button => button.text() === "确定")!.trigger("click");
    expect(wrapper.emitted("cancel")).toEqual([[]]);
    expect(wrapper.emitted("apply")).toEqual([[]]);
    expect(wrapper.emitted("update:modelValue")).toBeUndefined();
  });
});

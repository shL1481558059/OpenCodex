import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElButton, ElDrawer, ElFormItem, ElInput, ElInputNumber, ElSwitch, ElTable, ElTooltip } from "element-plus";
import {
  createCompatTexts,
  defaultChannel,
  handleChannelTypeChange,
} from "../state/channelDraft";
import ChannelEditorDrawer from "./ChannelEditorDrawer.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const draft = reactive(defaultChannel());
  const compat = reactive(createCompatTexts());
  const beforeClose = vi.fn();
  const onTypeChange = vi.fn(() => handleChannelTypeChange(draft, compat));
  const wrapper = mount(ChannelEditorDrawer, {
    attachTo: document.body,
    props: {
      modelValue: true,
      headersText: "{}",
      channelDraft: draft,
      compatTexts: compat,
      editingIndex: -1,
      isMobile: false,
      saveLoading: false,
      discoverLoading: false,
      beforeClose,
      onTypeChange,
      ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, draft, compat, beforeClose, onTypeChange };
}

describe("ChannelEditorDrawer", () => {
  it("标题、桌面宽度、移动尺寸与 before-close 保持", async () => {
    const { wrapper, beforeClose } = await render();
    const drawer = wrapper.findComponent(ElDrawer);
    expect(drawer.props("title")).toBe("新增渠道");
    expect(drawer.props("size")).toBe("720px");
    expect(drawer.props("beforeClose")).toBe(beforeClose);
    await wrapper.setProps({ editingIndex: 2, isMobile: true });
    expect(drawer.props("title")).toBe("编辑渠道");
    expect(drawer.props("size")).toBe("100%");
  });

  it("保存期间禁用抽屉关闭入口与取消按钮", async () => {
    const { wrapper } = await render({ saveLoading: true });
    const drawer = wrapper.findComponent(ElDrawer);
    expect(drawer.props("showClose")).toBe(false);
    expect(drawer.props("closeOnClickModal")).toBe(false);
    expect(drawer.props("closeOnPressEscape")).toBe(false);
    expect(wrapper.findAllComponents(ElButton).find(button => button.text() === "取消")!.props("disabled")).toBe(true);
  });

  it("直接编辑同一草稿和 compat，不创建额外副本", async () => {
    const { wrapper, draft, compat } = await render();
    const name = wrapper.findAllComponents(ElFormItem).find(item => item.props("label") === "名称")!;
    await name.find("input").setValue("新渠道名称");
    wrapper.findAllComponents(ElSwitch)[1].vm.$emit("update:modelValue", true);
    expect(draft.name).toBe("新渠道名称");
    expect(compat.enable_apply_patch_prompt_compat).toBe(true);
    expect(wrapper.props("channelDraft")).toBe(draft);
    expect(wrapper.props("compatTexts")).toBe(compat);
  });

  it("服务类型先写回草稿再通知父页应用图片契约", async () => {
    const { wrapper, draft, compat, onTypeChange } = await render();
    const type = wrapper.findAllComponents(ElFormItem).find(item => item.props("label") === "服务类型")!
      .findComponent({ name: "ElSelect" });
    type.vm.$emit("update:modelValue", "images");
    type.vm.$emit("change", "images");
    await flushPromises();
    expect(onTypeChange).toHaveBeenCalledOnce();
    expect(wrapper.emitted("type-change")).toEqual([[]]);
    expect(draft.type).toBe("images");
    expect(draft.retry_count).toBe(0);
    expect(compat.images_api_dialect).toBe("openai");
    expect(wrapper.text()).toContain("图片 API 方言");
    expect(wrapper.text()).not.toContain("Multi-Agent v2");
    const retry = wrapper.findAllComponents(ElFormItem).find(item => item.props("label") === "重试次数")!;
    expect(retry.findComponent(ElInputNumber).props("disabled")).toBe(true);
  });

  it.each([false, true])("模型映射增删与输入写回原数组，移动布局=%s", async isMobile => {
    const { wrapper, draft } = await render({ isMobile });
    await wrapper.findAllComponents(ElButton).find(button => button.text() === "添加模型")!.trigger("click");
    await flushPromises();
    expect(draft.models).toHaveLength(1);
    const inputs = isMobile
      ? wrapper.find(".model-mapping-card").findAll("input")
      : wrapper.findComponent(ElTable).findAll("input");
    await inputs[0].setValue("request-model");
    await inputs[1].setValue("upstream-model");
    expect(draft.models).toEqual([{ model: "request-model", upstream_model: "upstream-model" }]);
    const remove = wrapper.findAllComponents(ElButton).find(button =>
      isMobile ? button.text() === "删除映射" : button.props("circle") === true
    )!;
    await remove.trigger("click");
    expect(draft.models).toHaveLength(0);
    expect(wrapper.text()).toContain("暂无模型映射");
  });

  it("请求头单独通过模型绑定，数字清空仍保留原输入值", async () => {
    const { wrapper, draft } = await render();
    wrapper.findAllComponents(ElInput).find(input => input.props("placeholder") === '{"X-Test":"yes"}')!
      .vm.$emit("update:modelValue", '{"X-Test":"value"}');
    expect(wrapper.emitted("update:headersText")).toEqual([['{"X-Test":"value"}']]);
    const timeout = wrapper.findAllComponents(ElFormItem).find(item => item.props("label") === "超时秒数")!;
    timeout.findComponent(ElInputNumber).vm.$emit("update:modelValue", undefined);
    expect(draft.timeout_seconds).toBeUndefined();
  });

  it("思考提示与类型条件读取当前草稿，Responses 显示 WS 模式", async () => {
    const { wrapper, draft } = await render();
    expect(wrapper.text()).toContain("assistant.reasoning_content");
    draft.type = "messages";
    await flushPromises();
    expect(wrapper.text()).toContain("encrypted_content");
    draft.type = "responses";
    await flushPromises();
    expect(wrapper.text()).toContain("Responses WS 模式");
    expect(wrapper.text()).not.toContain("保留思考历史 (preserve_thinking_history)");
    expect(wrapper.text()).not.toContain("兼容 apply_patch 提示词");
  });

  it("developer 回退开关默认关闭，且仅对 Chat 渠道显示", async () => {
    const { wrapper, draft, compat } = await render();
    const field = () => wrapper.findAllComponents(ElFormItem)
      .find(item => item.text().includes("将 developer 映射为 system"))!;
    const toggle = field().findComponent(ElSwitch);

    expect(toggle.props("modelValue")).toBe(false);
    expect(field().findComponent(ElTooltip).props("content"))
      .toContain("默认保留 developer 角色及其历史位置");
    toggle.vm.$emit("update:modelValue", true);
    expect(compat.map_developer_to_system).toBe(true);

    draft.type = "messages";
    await flushPromises();
    expect(wrapper.text()).not.toContain("将 developer 映射为 system");
    draft.type = "chat";
    await flushPromises();
    expect(field().findComponent(ElSwitch).props("modelValue")).toBe(true);
  });

  it("发现、批量、取消和保存只发出命令，loading 保持", async () => {
    const { wrapper } = await render({ discoverLoading: true, saveLoading: true });
    const buttons = () => wrapper.findAllComponents(ElButton);
    expect(buttons().find(button => button.text() === "发现模型")!.props("loading")).toBe(true);
    expect(buttons().find(button => button.text() === "保存渠道")!.props("loading")).toBe(true);
    await wrapper.setProps({ discoverLoading: false, saveLoading: false });
    for (const [text, event] of [["发现模型", "discover"], ["批量编辑", "batch-edit"], ["取消", "cancel"], ["保存渠道", "save"]]) {
      await buttons().find(button => button.text() === text)!.trigger("click");
      expect(wrapper.emitted(event)).toEqual([[]]);
    }
    expect(wrapper.emitted("update:modelValue")).toBeUndefined();
  });
});

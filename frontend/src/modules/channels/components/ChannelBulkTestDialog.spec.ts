import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ElementPlus, { ElButton, ElDialog, ElInput, ElInputNumber, ElTable } from "element-plus";
import { createEmptyTestResult, summarizeBulkTestRows, type ChannelBulkTestRow } from "../state/channelDiagnostics";
import ChannelBulkTestDialog from "./ChannelBulkTestDialog.vue";

function createRow(): ChannelBulkTestRow {
  return {
    key: "primary:0", channel: { id: "primary", name: "主渠道", type: "chat", enabled: true },
    model: "gpt-4o", modelOptions: ["gpt-4o", "gpt-4.1"], status: "pending",
    result: createEmptyTestResult(),
  };
}
const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const rows = [createRow()];
  const wrapper = mount(ChannelBulkTestDialog, {
    attachTo: document.body,
    props: {
      modelValue: true,
      isMobile: false,
      form: { prompt: "你好", max_output_tokens: 256, concurrency: 3 },
      bulkTestRows: rows,
      bulkTestRunning: false,
      bulkTestSummary: summarizeBulkTestRows(rows),
      bulkTestRunButtonText: "开始测试",
      beforeClose: vi.fn(),
      ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return wrapper;
}

describe("ChannelBulkTestDialog", () => {
  it("桌面表格与移动卡片使用相同渠道和模型，保持宽度/全屏与行 key", async () => {
    const wrapper = await render();
    expect(wrapper.findComponent(ElDialog).props("width")).toBe("960px");
    expect(wrapper.findComponent(ElTable).props("rowKey")).toBe("key");
    expect(wrapper.findComponent(ElTable).props("maxHeight")).toBe("460");
    expect(wrapper.text()).toContain("主渠道");
    await wrapper.setProps({ isMobile: true });
    expect(wrapper.findComponent(ElDialog).props("fullscreen")).toBe(true);
    expect(wrapper.findComponent(ElTable).exists()).toBe(false);
    expect(wrapper.find(".bulk-test-card").text()).toContain("主渠道");
    expect(wrapper.find(".bulk-test-card").text()).toContain("等待测试");
  });

  it("表单 patch 保留数值清空事件，不修改父页 form", async () => {
    const form = { prompt: "你好", max_output_tokens: 256, concurrency: 3 };
    const wrapper = await render({ form });
    wrapper.findAllComponents(ElInput).find(input => input.props("type") === "textarea")!
      .vm.$emit("update:modelValue", "测试提示词");
    const inputs = wrapper.findAllComponents(ElInputNumber);
    inputs[0].vm.$emit("update:modelValue", undefined);
    inputs[1].vm.$emit("update:modelValue", 7);
    expect(wrapper.emitted("form-change")).toEqual([
      [{ prompt: "测试提示词" }], [{ max_output_tokens: undefined }], [{ concurrency: 7 }],
    ]);
    expect(form).toEqual({ prompt: "你好", max_output_tokens: 256, concurrency: 3 });
    expect(inputs[0].props("min")).toBe(1);
    expect(inputs[1].props("max")).toBe(10);
  });

  it.each([false, true])("行模型变化携带原行对象，移动布局=%s", async isMobile => {
    const row = createRow();
    const wrapper = await render({ isMobile, bulkTestRows: [row] });
    wrapper.findComponent({ name: "ElSelect" }).vm.$emit("update:modelValue", "gpt-4.1");
    expect(wrapper.emitted("row-model-change")).toEqual([[row, "gpt-4.1"]]);
    expect(row.model).toBe("gpt-4o");
  });

  it("运行中只改变关闭策略与按钮状态，before-close 继续使用父页回调", async () => {
    const beforeClose = vi.fn();
    const wrapper = await render({ bulkTestRunning: true, beforeClose, bulkTestRunButtonText: "测试中" });
    const dialog = wrapper.findComponent(ElDialog);
    expect(dialog.props("closeOnClickModal")).toBe(false);
    expect(dialog.props("beforeClose")).toBe(beforeClose);
    const buttons = wrapper.findAllComponents(ElButton);
    expect(buttons.find(button => button.text() === "测试中")!.props("loading")).toBe(true);
    await buttons.find(button => button.text() === "取消测试")!.trigger("click");
    await buttons.find(button => button.text() === "关闭")!.trigger("click");
    expect(wrapper.emitted("cancel")).toEqual([[]]);
    expect(wrapper.emitted("close")).toEqual([[]]);
    expect(wrapper.emitted("update:modelValue")).toBeUndefined();
    await wrapper.setProps({ bulkTestRunning: false, bulkTestRunButtonText: "重新测试" });
    expect(dialog.props("closeOnClickModal")).toBe(true);
    await wrapper.findAllComponents(ElButton).find(button => button.text() === "重新测试")!.trigger("click");
    expect(wrapper.emitted("run")).toEqual([[]]);
  });

  it("运行结果与汇总按新 props 更新，没有额外状态快照", async () => {
    const row = createRow();
    row.status = "success";
    row.result.phase = "success";
    row.result.response.output_text = "诊断成功";
    row.result.duration_ms = 0;
    const wrapper = await render({
      isMobile: true, bulkTestRows: [row], bulkTestSummary: summarizeBulkTestRows([row]),
    });
    expect(wrapper.text()).toContain("成功 1");
    expect(wrapper.text()).toContain("诊断成功");
    expect(wrapper.text()).toContain("0 ms");
    const cancelled = { ...row, status: "cancelled" as const };
    await wrapper.setProps({ bulkTestRows: [cancelled], bulkTestSummary: summarizeBulkTestRows([cancelled]) });
    expect(wrapper.text()).toContain("取消 1");
    expect(wrapper.find(".bulk-test-output").text()).toBe("已取消");
  });

  it.each([false, true])("空列表保留空态并禁用运行，移动布局=%s", async isMobile => {
    const wrapper = await render({ isMobile, bulkTestRows: [], bulkTestSummary: summarizeBulkTestRows([]) });
    expect(wrapper.text()).toContain("暂无测试渠道");
    expect(wrapper.findAllComponents(ElButton).find(button => button.text() === "开始测试")!.props("disabled")).toBe(true);
  });
});

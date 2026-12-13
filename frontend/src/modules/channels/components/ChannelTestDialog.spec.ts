import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ElementPlus, { ElAlert, ElAutocomplete, ElButton, ElCollapse, ElDescriptions, ElDialog, ElInput } from "element-plus";
import type { Channel } from "../api/channels";
import { createEmptyTestResult } from "../state/channelDiagnostics";
import ChannelTestDialog from "./ChannelTestDialog.vue";

const channel: Channel = {
  id: "primary", name: "主渠道", owner_username: "admin", group_name: "生产", type: "chat",
  baseurl: "https://example.com/v1", apikey: "", auth_mode: "bearer", headers: {}, compat: {},
  timeout_seconds: 60, circuit_break_duration_seconds: 30, retry_count: 0, priority: 10,
  capacity: 8, active_requests: 2, enabled: true, health_status: "closed",
  models: [{ model: "gpt-4o", upstream_model: "gpt-4o" }],
};
const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const wrapper = mount(ChannelTestDialog, {
    attachTo: document.body,
    props: {
      modelValue: true,
      title: "测试连接 - 主渠道",
      isMobile: false,
      testingChannel: channel,
      form: { model: "gpt-4o", prompt: "你好" },
      modelOptions: ["gpt-4o", "GPT-4.1", "claude"],
      testResult: null,
      testLoading: false,
      ...overrides,
    },
    global: { plugins: [ElementPlus], stubs: { teleport: true } },
  });
  mounted.push(wrapper);
  await flushPromises();
  return wrapper;
}

describe("ChannelTestDialog", () => {
  it("保留渠道摘要、桌面宽度和移动全屏", async () => {
    const wrapper = await render();
    expect(wrapper.text()).toContain("主渠道");
    expect(wrapper.text()).toContain("primary");
    expect(wrapper.text()).toContain("启用");
    expect(wrapper.findComponent(ElDialog).props("width")).toBe("640px");
    expect(wrapper.findComponent(ElDescriptions).props("column")).toBe(2);
    await wrapper.setProps({ isMobile: true });
    expect(wrapper.findComponent(ElDialog).props("fullscreen")).toBe(true);
    expect(wrapper.findComponent(ElDescriptions).props("column")).toBe(1);
  });

  it("字段通过事件写回，组件不修改父页 form", async () => {
    const form = { model: "gpt-4o", prompt: "你好" };
    const wrapper = await render({ form });
    await wrapper.findComponent(ElAutocomplete).find("input").setValue("gpt-4.1");
    await wrapper.findAllComponents(ElInput).find(input => input.props("type") === "textarea")!
      .find("textarea").setValue("测试提示词");
    expect(wrapper.emitted("model-change")?.at(-1)).toEqual(["gpt-4.1"]);
    expect(wrapper.emitted("prompt-change")?.at(-1)).toEqual(["测试提示词"]);
    expect(form).toEqual({ model: "gpt-4o", prompt: "你好" });
  });

  it("模型建议保持原大小写无关筛选，读取当前选项", async () => {
    const wrapper = await render();
    const callback = vi.fn();
    const suggest = wrapper.findComponent({ name: "ElAutocomplete" }).props("fetchSuggestions") as (
      query: string, callback: (values: { value: string }[]) => void
    ) => void;
    suggest("GPT", callback);
    expect(callback).toHaveBeenLastCalledWith([{ value: "gpt-4o" }, { value: "GPT-4.1" }]);
    await wrapper.setProps({ modelOptions: ["new-model"] });
    suggest("new", callback);
    expect(callback).toHaveBeenLastCalledWith([{ value: "new-model" }]);
  });

  it("测试和关闭按钮只发出动作，visible 和 closed 事件各自转发", async () => {
    const wrapper = await render({ testLoading: true });
    const buttons = wrapper.findAllComponents(ElButton);
    const test = buttons.find(button => button.text() === "测试连接")!;
    expect(test.props("loading")).toBe(true);
    await wrapper.setProps({ testLoading: false });
    await test.trigger("click");
    await buttons.find(button => button.text() === "关闭")!.trigger("click");
    expect(wrapper.emitted("test")).toEqual([[]]);
    expect(wrapper.emitted("close")).toEqual([[]]);
    expect(wrapper.emitted("update:modelValue")).toBeUndefined();
    const dialog = wrapper.findComponent(ElDialog);
    dialog.vm.$emit("update:modelValue", false);
    dialog.vm.$emit("closed");
    expect(wrapper.emitted("update:modelValue")).toEqual([[false]]);
    expect(wrapper.emitted("closed")).toEqual([[]]);
  });

  it("无结果不显示 alert 或详情，空渠道不显示摘要", async () => {
    const wrapper = await render({ testingChannel: null });
    expect(wrapper.findComponent(ElDescriptions).exists()).toBe(false);
    expect(wrapper.findComponent(ElAlert).exists()).toBe(false);
    expect(wrapper.findComponent(ElCollapse).exists()).toBe(false);
  });

  it("结果阶段、耗时和错误原文按既有格式显示", async () => {
    const result = createEmptyTestResult();
    result.phase = "streaming";
    result.response.output_text = "正在输出";
    result.duration_ms = 0;
    const wrapper = await render({ testResult: result });
    expect(wrapper.findComponent(ElAlert).props("title")).toBe("正在测试连接");
    expect(wrapper.text()).toContain("正在输出");
    expect(wrapper.text()).toContain("耗时 0 ms");
    await wrapper.setProps({ testResult: { ...result, phase: "error", error: "upstream raw error" } });
    expect(wrapper.findComponent(ElAlert).props("type")).toBe("error");
    expect(wrapper.text()).toContain("upstream raw error");
  });

  it("详情与原始事件保持 JSON 和字符串原文展示", async () => {
    const result = createEmptyTestResult();
    result.details = {
      status_code: 200, upstream_response: { output: "ok" },
      error_response: "raw failure", upstream_request: { model: "upstream-model" },
    };
    result.raw_events = [{ event: "response.completed", data: { output_text: "ok" } }];
    const wrapper = await render({ testResult: result });
    expect(wrapper.findComponent(ElCollapse).exists()).toBe(true);
    expect(wrapper.text()).toContain('"status_code": 200');
    expect(wrapper.text()).toContain('"output": "ok"');
    expect(wrapper.text()).toContain("raw failure");
    expect(wrapper.text()).toContain("upstream-model");
    expect(wrapper.text()).toContain("response.completed");
    await wrapper.setProps({ testResult: { ...result, details: null } });
    expect(wrapper.findComponent(ElCollapse).exists()).toBe(true);
    expect(wrapper.findAll(".channel-test-detail-title").map(item => item.text())).toEqual(["原始事件"]);
  });
});

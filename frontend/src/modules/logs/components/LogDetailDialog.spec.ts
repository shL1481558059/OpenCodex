import { afterEach, describe, expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ElementPlus, { ElButton, ElDescriptions, ElDialog, ElTabPane } from "element-plus";
import VueJsonPretty from "vue-json-pretty";
import type { LogDetailRecord } from "../api/logs";
import LogDetailDialog from "./LogDetailDialog.vue";

const detail: LogDetailRecord = {
  id: "main-log", request_id: "request-1", request_type: "main", parent_request_log_id: "parent-log",
  model: "request-model", upstream_model: "upstream-model", upstream_response_model: "response-model",
  channel_name: "主渠道", status_code: 200, is_stream: 1, input_tokens: 20, output_tokens: 10,
  duration_ms: 2000, ttft_ms: 1000, attempt_count: 2, failed_attempt_count: 1,
  request_headers: '{"X-Test":"value"}', request_body: '{"messages":[]}',
  upstream_request_body: '{"input":[]}', upstream_response_body: '{"output":[]}',
  response_body: '{"choices":[]}', ocr_json: '{"ocr":true}', web_search_json: '{"search":true}',
};
const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const wrapper = mount(LogDetailDialog, {
    attachTo: document.body,
    props: {
      modelValue: true,
      isMobile: false,
      loading: false,
      error: "",
      selectedLog: detail,
      activeContentType: "request_headers",
      detailContent: detail.request_headers ?? null,
      contentType: "request_headers",
      contentLoading: false,
      contentError: "",
      ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return wrapper;
}

describe("LogDetailDialog", () => {
  it("借用原详情，保留桌面/移动尺寸与状态、attempt、token 和速度", async () => {
    const wrapper = await render();
    expect(wrapper.props("selectedLog")).toBe(detail);
    expect(wrapper.findComponent(ElDialog).props("width")).toBe("900px");
    expect(wrapper.findComponent(ElDescriptions).props("column")).toBe(2);
    expect(wrapper.text()).toContain("主渠道");
    expect(wrapper.text()).toContain("共 2 次");
    expect(wrapper.text()).toContain("失败 1 次");
    expect(wrapper.text()).toContain("5.0 tok/s");
    expect(wrapper.text()).toContain("10.0 tok/s");
    await wrapper.setProps({ isMobile: true });
    expect(wrapper.findComponent(ElDialog).props("fullscreen")).toBe(true);
    expect(wrapper.findComponent(ElDescriptions).props("column")).toBe(1);
  });

  it("保留七个 Tab 次序，但只挂载当前 Tab 的 JSON 并复制其已加载内容", async () => {
    const wrapper = await render();
    const tabs = wrapper.findAllComponents(ElTabPane);
    expect(tabs.map(tab => tab.props("label"))).toEqual([
      "请求头", "原始请求", "转换后请求", "转换前响应", "转换后响应", "OCR 元数据", "Web Search",
    ]);
    const json = wrapper.findAllComponents(VueJsonPretty);
    expect(json).toHaveLength(1);
    expect(json[0].props("data")).toEqual({ "X-Test": "value" });
    expect(json[0].props("deep")).toBe(1);
    await tabs[0].findComponent(ElButton).trigger("click");
    expect(wrapper.emitted("copy")).toEqual([["请求头", detail.request_headers]]);
    expect(detail.request_headers).toBe('{"X-Test":"value"}');
  });

  it("切到其他 Tab 时只渲染该 Tab，保留局部加载和失败重试状态", async () => {
    const wrapper = await render({
      activeContentType: "request_body",
      detailContent: '{"messages":[]}',
      contentType: "request_body",
    });
    expect(wrapper.findAllComponents(VueJsonPretty)).toHaveLength(1);
    expect(wrapper.findComponent(VueJsonPretty).props("data")).toEqual({ messages: [] });

    await wrapper.setProps({ contentLoading: true, detailContent: null, contentType: "response_body" });
    expect(wrapper.findAllComponents(VueJsonPretty)).toHaveLength(0);
    expect(wrapper.text()).toContain("正在加载原始请求");

    await wrapper.setProps({ contentLoading: false, contentError: "读取失败" });
    expect(wrapper.text()).toContain("读取失败");
    const retry = wrapper.findAllComponents(ElButton).find(button => button.text() === "重试");
    await retry?.trigger("click");
    expect(wrapper.emitted("retry-section")).toEqual([[]]);
  });

  it("父日志和主请求关联动作保留原载荷，缺 ID 时禁用关联", async () => {
    const wrapper = await render();
    const buttons = () => wrapper.findAllComponents(ElButton);
    await buttons().find(button => button.text() === "#parent-log")!.trigger("click");
    await buttons().find(button => button.text() === "查看同请求 OCR 子日志")!.trigger("click");
    await buttons().find(button => button.text() === "查看渠道尝试记录")!.trigger("click");
    expect(wrapper.emitted("open-parent")).toEqual([["parent-log"]]);
    expect(wrapper.emitted("related")).toEqual([["request-1", "ocr"], ["request-1", "attempt"]]);
    await wrapper.setProps({ selectedLog: { ...detail, id: null } });
    expect(buttons().filter(button => button.text().startsWith("查看")).every(button => button.props("disabled"))).toBe(true);
  });

  it.each(["ocr", "attempt"])("%s 子日志只显示返回主请求动作", async request_type => {
    const wrapper = await render({ selectedLog: { ...detail, request_type } });
    const related = wrapper.findAllComponents(ElButton).filter(button => button.text().startsWith("查看"));
    expect(related.map(button => button.text())).toEqual(["查看主请求日志"]);
    await related[0].trigger("click");
    expect(wrapper.emitted("related")).toEqual([["request-1", "main"]]);
  });

  it("加载错误优先于旧详情，内容错误和非法 JSON 保留原文", async () => {
    const wrapper = await render({ error: "详情读取失败", loading: true });
    expect(wrapper.text()).toContain("详情读取失败");
    expect(wrapper.findComponent(ElDescriptions).exists()).toBe(false);
    await wrapper.setProps({ error: "", loading: false, selectedLog: { ...detail, error: "upstream raw error", request_headers: "not json" } });
    expect(wrapper.text()).toContain("upstream raw error");
    await wrapper.setProps({ detailContent: "not json", contentType: "request_headers" });
    expect(wrapper.findAllComponents(VueJsonPretty)[0].props("data")).toBe("not json");
  });

  it("visible 和退场通知交给父页面，不复制详情或提前释放", async () => {
    const wrapper = await render();
    const dialog = wrapper.findComponent(ElDialog);
    dialog.vm.$emit("update:modelValue", false);
    dialog.vm.$emit("closed");
    await flushPromises();
    expect(wrapper.emitted("update:modelValue")).toEqual([[false]]);
    expect(wrapper.emitted("closed")).toEqual([[]]);
    expect(wrapper.props("selectedLog")).toBe(detail);
  });
});

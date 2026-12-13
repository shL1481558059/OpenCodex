import { afterEach, describe, expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElEmpty } from "element-plus";
import LogMobileList from "./LogMobileList.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const logs = reactive([{
    id: "log", request_id: "request", request_status: "success", request_type: "main", model: "inbound",
    upstream_model: "upstream", upstream_response_model: "response", owner_username: "owner",
    channel_name: "主渠道", api_key_name: "调用密钥", status_code: 0, input_tokens: 20, output_tokens: 10,
    duration_ms: 2000, ttft_ms: 1000, is_stream: 1, cost: 1.5, cost_currency: "CNY", pricing_phase: "peak",
  }]);
  const wrapper = mount(LogMobileList, {
    attachTo: document.body,
    props: { logs, loading: false, ...overrides },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, logs };
}

describe("LogMobileList", () => {
  it("借用同一行，原字段、零状态码、流式/token/速度和计价保持", async () => {
    const { wrapper, logs } = await render();
    expect(wrapper.props("logs")).toBe(logs);
    expect(wrapper.text()).toContain("inbound");
    expect(wrapper.text()).toContain("→ upstream");
    expect(wrapper.find(".log-mobile-card__model > div:first-child > span").element.textContent).toBe(" → upstream");
    expect(wrapper.text()).toContain("response");
    expect(wrapper.text()).toContain("owner / 调用密钥");
    expect(wrapper.text()).toContain("主渠道");
    expect(wrapper.findAll(".log-mobile-card__grid dd")[2].text()).toBe("0");
    expect(wrapper.text()).toContain("流式 · 入 20 / 缓 0 / 出 10");
    expect(wrapper.text()).toContain("5.0 tok/s");
    expect(wrapper.text()).toContain("¥1.500000 CNY");
    expect(wrapper.text()).toContain("峰");
  });

  it("复制按钮保持真实图标和载荷，详情仍发出原行", async () => {
    const { wrapper, logs } = await render();
    const copy = wrapper.find('button[aria-label="复制请求 ID"]');
    expect(copy.find("svg").exists()).toBe(true);
    await copy.trigger("click");
    await wrapper.find(".log-mobile-card__detail").trigger("click");
    expect(wrapper.emitted("copy")).toEqual([["请求 ID", "request"]]);
    expect(wrapper.emitted("detail")?.[0][0]).toBe(logs[0]);
  });

  it("原 id/旧 request_log_id/最终回落 key 在重排时复用对应 DOM", async () => {
    const logs = [
      { id: "id", request_id: "first" },
      { request_log_id: "legacy", request_id: "second" },
      { request_id: "third", created_at: 1 },
    ];
    const { wrapper } = await render({ logs });
    const initial = wrapper.findAll("article").map(article => article.element);
    await wrapper.setProps({ logs: [logs[2], logs[0], logs[1]] });
    const current = wrapper.findAll("article").map(article => article.element);
    expect(current[0]).toBe(initial[2]);
    expect(current[1]).toBe(initial[0]);
    expect(current[2]).toBe(initial[1]);
  });

  it("缺少请求 ID 不显示复制，同名上游不重复箭头，未知计价不造 tag", async () => {
    const { wrapper } = await render({ logs: [{ model: "same", upstream_model: "same", pricing_phase: "unknown" }] });
    expect(wrapper.find('button[aria-label="复制请求 ID"]').exists()).toBe(false);
    expect(wrapper.find(".log-mobile-card__model").text()).not.toContain("→");
    expect(wrapper.find(".token-cell .el-tag").exists()).toBe(false);
    expect(wrapper.text()).toContain("查看详情");
  });

  it("空态仅在加载完成时显示，加载中不伪造行", async () => {
    const { wrapper } = await render({ logs: [] });
    expect(wrapper.findComponent(ElEmpty).props("description")).toBe("暂无日志");
    await wrapper.setProps({ loading: true });
    expect(wrapper.findComponent(ElEmpty).exists()).toBe(false);
    expect(wrapper.findAll("article")).toHaveLength(0);
  });
});

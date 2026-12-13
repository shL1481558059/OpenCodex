import { afterEach, describe, expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus, { ElButton, ElTable, ElTableColumn } from "element-plus";
import { LOG_COLUMN_DEFINITIONS } from "../state/logColumns";
import LogTable from "./LogTable.vue";

const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const logs = reactive([{
    id: "log", request_id: "request", request_status: "success", request_type: "main", model: "inbound",
    upstream_model: "upstream", upstream_response_model: "response", owner_username: "owner",
    channel_name: "主渠道", api_key_name: "调用密钥", input_tokens: 20, output_tokens: 10,
    duration_ms: 2000, ttft_ms: 1000, is_stream: 1, cost: 1.5, cost_currency: "CNY", pricing_phase: "off_peak",
  }]);
  const wrapper = mount(LogTable, {
    attachTo: document.body,
    props: { logs, columns: LOG_COLUMN_DEFINITIONS, loading: false, ...overrides },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return { wrapper, logs };
}

describe("LogTable", () => {
  it("借用原行和列，保留全部动态配置与固定操作列", async () => {
    const { wrapper, logs } = await render();
    expect(wrapper.props("logs")).toBe(logs);
    expect(wrapper.props("columns")).toBe(LOG_COLUMN_DEFINITIONS);
    expect(wrapper.findComponent(ElTable).props("data")).toBe(logs);
    const columns = wrapper.findAllComponents(ElTableColumn);
    expect(columns.map(column => column.props("label"))).toEqual([...LOG_COLUMN_DEFINITIONS.map(column => column.label), "操作"]);
    for (let index = 0; index < LOG_COLUMN_DEFINITIONS.length; index += 1) {
      const expected = LOG_COLUMN_DEFINITIONS[index];
      expect(columns[index].props("prop")).toBe(expected.prop);
      expect(columns[index].props("width")).toBe(expected.width ?? "");
      expect(columns[index].props("minWidth")).toBe(expected.minWidth ?? "");
      expect(columns[index].props("showOverflowTooltip")).toBe(expected.showOverflowTooltip);
    }
    expect(columns.at(-1)!.props("fixed")).toBe("right");
    expect(columns.at(-1)!.props("width")).toBe("90");
  });

  it("模型/时间/耗时/token/速度/计价/普通列沿原格式展示", async () => {
    const { wrapper } = await render();
    expect(wrapper.text()).toContain("inbound");
    expect(wrapper.text()).toContain("upstream");
    expect(wrapper.text()).toContain("response");
    expect(wrapper.text()).toContain("创建:");
    expect(wrapper.text()).toContain("2.00 s");
    expect(wrapper.text()).toContain("1.00 s");
    expect(wrapper.text()).toContain("入 20 / 缓 0 / 出 10");
    expect(wrapper.text()).toContain("5.0 tok/s");
    expect(wrapper.text()).toContain("¥1.500000 CNY");
    expect(wrapper.text()).toContain("谷");
    expect(wrapper.text()).toContain("主渠道");
    expect(wrapper.text()).toContain("调用密钥");
  });

  it("详情只发出原行，列可见性/顺序由父页更新，不修改数组", async () => {
    const { wrapper, logs } = await render();
    await wrapper.findComponent(ElButton).trigger("click");
    expect(wrapper.emitted("detail")?.[0][0]).toBe(logs[0]);
    const columns = [LOG_COLUMN_DEFINITIONS[6], LOG_COLUMN_DEFINITIONS[1]];
    await wrapper.setProps({ columns });
    await flushPromises();
    expect(wrapper.findAllComponents(ElTableColumn).map(column => column.props("label"))).toEqual(["模型", "请求", "操作"]);
    expect(wrapper.props("columns")).toBe(columns);
    expect(logs).toHaveLength(1);
  });

  it("空数据仍使用原 table 空态，加载状态不创建伪日志", async () => {
    const { wrapper } = await render({ logs: [] });
    expect(wrapper.text()).toContain("暂无日志");
    expect(wrapper.findComponent(ElTable).props("emptyText")).toBe("暂无日志");
    await wrapper.setProps({ loading: true });
    expect(wrapper.findComponent(ElTable).props("data")).toEqual([]);
    expect(wrapper.findAllComponents(ElButton)).toHaveLength(0);
  });
});

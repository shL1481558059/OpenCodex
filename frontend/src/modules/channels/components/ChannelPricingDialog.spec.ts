import { afterEach, describe, expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ElementPlus, { ElButton, ElDialog, ElPopconfirm, ElTable } from "element-plus";
import type { ChannelModelInfoItem } from "../api/channels";
import { channelPricingRowKey } from "../state/channelPricing";
import ChannelPricingDialog from "./ChannelPricingDialog.vue";

const globalModel = {
  provider_code: "openai", model_key: "gpt-4o", display_name: "GPT-4o",
  catalog: { context_window: 128000 },
  pricing: {
    time_zone: "Asia/Shanghai", off_peak_windows: [{ start: "01:00", end: "06:00", days: [] }],
    rules: [{ billing_item: "input", billing_mode: "per_million_tokens", unit_price: 1, enabled: true,
      off_peak_enabled: true, off_peak_unit_price: 0.5 }],
  },
};
const rows: ChannelModelInfoItem[] = [
  { request_model: "gpt-4o", upstream_model: "gpt-4o", overridden: false, global_model: globalModel, override_model: null },
  { request_model: "claude", upstream_model: "claude-new", overridden: true, global_model: globalModel,
    override_model: { id: "override-claude", model_key: "claude", display_name: "Custom", catalog: { context_window: 64000 } } },
];
const mounted: Array<{ unmount: () => void }> = [];
afterEach(() => mounted.splice(0).forEach(wrapper => wrapper.unmount()));

async function render(overrides = {}) {
  const wrapper = mount(ChannelPricingDialog, {
    attachTo: document.body,
    props: {
      modelValue: true, title: "模型信息 - 主渠道", isMobile: false,
      channelPricingRows: rows, channelPricingLoading: false, channelPricingRestoringId: "",
      ...overrides,
    },
    global: { plugins: [ElementPlus] },
  });
  mounted.push(wrapper);
  await flushPromises();
  return wrapper;
}

describe("ChannelPricingDialog", () => {
  it("桌面与移动使用同一模型事实，保持原行 key、继承与覆盖", async () => {
    const wrapper = await render();
    expect(wrapper.findComponent(ElDialog).props("width")).toBe("1080px");
    expect(wrapper.findComponent(ElTable).props("rowKey")).toBe(channelPricingRowKey);
    expect(wrapper.text()).toContain("继承全局");
    expect(wrapper.text()).toContain("覆盖全局");
    await wrapper.setProps({ isMobile: true });
    expect(wrapper.findComponent(ElDialog).props("fullscreen")).toBe(true);
    const cards = wrapper.findAll(".pricing-model-card");
    expect(cards[0].text()).toContain("128,000");
    expect(cards[1].text()).toContain("64,000");
    expect(cards[0].text()).toContain("Catalog：全局");
    expect(cards[1].text()).toContain("Catalog：渠道");
    expect(cards[0].text()).toContain("1 峰 / 0.5 谷");
  });

  it("编辑与恢复发出原行，恢复确认只出现在可恢复覆盖行", async () => {
    const wrapper = await render({ isMobile: true });
    const edits = wrapper.findAllComponents(ElButton).filter(button => button.text() === "编辑");
    await edits[0].trigger("click");
    expect(wrapper.emitted("edit")).toEqual([[rows[0]]]);
    const confirmations = wrapper.findAllComponents(ElPopconfirm);
    expect(confirmations).toHaveLength(1);
    expect(confirmations[0].props("title")).toBe("恢复为全局配置？");
    confirmations[0].vm.$emit("confirm");
    expect(wrapper.emitted("restore")).toEqual([[rows[1]]]);
    await wrapper.setProps({ channelPricingRestoringId: "override-claude" });
    expect(wrapper.findAllComponents(ElButton).find(button => button.text() === "恢复默认")!.props("loading")).toBe(true);
  });

  it("刷新与关闭保持原动作，loading 不产生额外列表状态", async () => {
    const wrapper = await render({ channelPricingLoading: true });
    const buttons = () => wrapper.findAllComponents(ElButton);
    expect(buttons().find(button => button.text() === "刷新")!.props("loading")).toBe(true);
    await wrapper.setProps({ channelPricingLoading: false });
    await buttons().find(button => button.text() === "刷新")!.trigger("click");
    await buttons().find(button => button.text() === "关闭")!.trigger("click");
    expect(wrapper.emitted("refresh")).toEqual([[]]);
    expect(wrapper.emitted("update:modelValue")).toEqual([[false]]);
  });

  it("恢复后读取新 props，没有旧覆盖缓存", async () => {
    const wrapper = await render({ isMobile: true });
    await wrapper.setProps({ channelPricingRows: [{ ...rows[1], overridden: false, override_model: null }] });
    expect(wrapper.text()).toContain("继承全局");
    expect(wrapper.text()).not.toContain("覆盖全局");
    expect(wrapper.findAllComponents(ElPopconfirm)).toHaveLength(0);
    expect(wrapper.text()).toContain("128,000");
  });

  it.each([false, true])("保留原空态，移动布局=%s", async isMobile => {
    const wrapper = await render({ isMobile, channelPricingRows: [] });
    expect(wrapper.text()).toContain("暂无上游模型");
  });
});

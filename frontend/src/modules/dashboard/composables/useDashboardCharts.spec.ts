import { describe, expect, it, vi } from "vitest";
import { defineComponent, h, nextTick, ref, type Ref } from "vue";
import { mount } from "@vue/test-utils";

const initMock = vi.fn();
const useMock = vi.fn();
const disposeMock = vi.fn();
const resizeMock = vi.fn();
const setOptionMock = vi.fn();
const observeMock = vi.fn();
const disconnectMock = vi.fn();

vi.mock("echarts/core", () => ({
  init: (element: HTMLElement) => {
    initMock(element);
    return { setOption: setOptionMock, resize: resizeMock, dispose: disposeMock };
  },
  use: (...args: unknown[]) => useMock(...args),
}));
vi.mock("echarts/charts", () => ({ LineChart: {}, PieChart: {}, BarChart: {} }));
vi.mock("echarts/components", () => ({
  GridComponent: {},
  LegendComponent: {},
  TitleComponent: {},
  TooltipComponent: {},
}));
vi.mock("echarts/renderers", () => ({ CanvasRenderer: {} }));

class FakeResizeObserver {
  observe = observeMock;
  disconnect = disconnectMock;
  unobserve = vi.fn();
}

import { DASHBOARD_CHART_KEYS, useDashboardCharts, type DashboardChartKey } from "./useDashboardCharts";

function createHarness() {
  const containers = Object.fromEntries(
    DASHBOARD_CHART_KEYS.map((key) => [key, ref<HTMLElement | null>(null)]),
  ) as Record<DashboardChartKey, Ref<HTMLElement | null>>;
  const isDark = ref(false);

  const TestComponent = defineComponent({
    setup() {
      useDashboardCharts({ containers, getOption: () => ({ series: [] }), isDark });
      return () =>
        h(
          "div",
          DASHBOARD_CHART_KEYS.map((key) =>
            h("div", {
              key,
              ref: (element: unknown) => {
                containers[key].value = element instanceof HTMLElement ? element : null;
              },
            }),
          ),
        );
    },
  });
  return { containers, isDark, TestComponent };
}

async function flush(): Promise<void> {
  await nextTick();
  await nextTick();
  await nextTick();
}

describe("useDashboardCharts", () => {
  it("挂载后初始化全部图表，主题变化重绘，卸载时 dispose 并断开 ResizeObserver", async () => {
    vi.stubGlobal("ResizeObserver", FakeResizeObserver);
    initMock.mockClear();
    useMock.mockClear();
    disposeMock.mockClear();
    setOptionMock.mockClear();
    observeMock.mockClear();
    disconnectMock.mockClear();

    const { isDark, TestComponent } = createHarness();
    const wrapper = mount(TestComponent);
    await flush();

    expect(initMock).toHaveBeenCalledTimes(DASHBOARD_CHART_KEYS.length);
    expect(useMock).toHaveBeenCalledTimes(1);
    expect(observeMock).toHaveBeenCalledTimes(DASHBOARD_CHART_KEYS.length);
    expect(setOptionMock).toHaveBeenCalledTimes(DASHBOARD_CHART_KEYS.length);

    // 主题切换：整批 setOption 重绘（不重建实例）。
    isDark.value = true;
    await flush();
    expect(setOptionMock).toHaveBeenCalledTimes(DASHBOARD_CHART_KEYS.length * 2);
    expect(initMock).toHaveBeenCalledTimes(DASHBOARD_CHART_KEYS.length);

    wrapper.unmount();
    expect(disposeMock).toHaveBeenCalledTimes(DASHBOARD_CHART_KEYS.length);
    expect(disconnectMock).toHaveBeenCalledTimes(1);
    vi.unstubAllGlobals();
  });
});

import { nextTick, onBeforeUnmount, onMounted, watch, type Ref } from "vue";
import { BarChart, LineChart, PieChart } from "echarts/charts";
import { GridComponent, LegendComponent, TitleComponent, TooltipComponent } from "echarts/components";
import { init, use, type EChartsCoreOption, type EChartsType } from "echarts/core";
import { CanvasRenderer } from "echarts/renderers";

/**
 * 仪表盘图表生命周期。
 *
 * - 能力注册只执行一次（按需引入 chart/component/renderer，保持体积可控）；
 * - 挂载后 `nextTick` 初始化全部实例，卸载时统一 dispose 并断开 ResizeObserver；
 * - 主题变化由调用方重新计算 option，本组合式负责整批重绘；
 * - 容器尺寸变化交给 ResizeObserver（侧边栏折叠/移动端断点都能覆盖）。
 */

export type DashboardChartKey = "cost" | "token" | "ttft" | "cache" | "rpm" | "model" | "errorDist";

export const DASHBOARD_CHART_KEYS: readonly DashboardChartKey[] = [
  "cost",
  "token",
  "ttft",
  "cache",
  "rpm",
  "model",
  "errorDist",
];

export interface UseDashboardChartsOptions {
  containers: Record<DashboardChartKey, Ref<HTMLElement | null>>;
  /** 按 key 计算最新 option；只有已初始化的实例会被重绘。 */
  getOption: (key: DashboardChartKey) => EChartsCoreOption;
  /** 深浅色主题；变化时整批重绘。 */
  isDark: Ref<boolean>;
}

export interface UseDashboardChartsResult {
  renderAll(): void;
  renderOne(key: DashboardChartKey): void;
  resizeAll(): void;
  disposeAll(): void;
}

let capabilitiesRegistered = false;

/** 幂等注册 ECharts 能力（模块被多次 import 时只执行一次）。 */
export function registerDashboardEchartsCapabilities(): void {
  if (capabilitiesRegistered) return;
  use([LineChart, PieChart, BarChart, GridComponent, LegendComponent, TitleComponent, TooltipComponent, CanvasRenderer]);
  capabilitiesRegistered = true;
}

export function useDashboardCharts(options: UseDashboardChartsOptions): UseDashboardChartsResult {
  const { containers, getOption, isDark } = options;
  const instances = new Map<DashboardChartKey, EChartsType>();
  let resizeObserver: ResizeObserver | null = null;

  function renderOne(key: DashboardChartKey): void {
    const instance = instances.get(key);
    if (!instance) return;
    instance.setOption(getOption(key), true);
  }

  function renderAll(): void {
    for (const key of DASHBOARD_CHART_KEYS) renderOne(key);
  }

  function resizeAll(): void {
    for (const instance of instances.values()) instance.resize();
  }

  function initOne(key: DashboardChartKey): void {
    if (instances.has(key)) return;
    const container = containers[key]?.value;
    if (!container) return;
    const instance = init(container);
    instances.set(key, instance);
    resizeObserver?.observe(container);
  }

  function initAll(): void {
    registerDashboardEchartsCapabilities();
    for (const key of DASHBOARD_CHART_KEYS) initOne(key);
  }

  function disposeAll(): void {
    resizeObserver?.disconnect();
    resizeObserver = null;
    for (const instance of instances.values()) instance.dispose();
    instances.clear();
  }

  onMounted(async () => {
    await nextTick();
    if (typeof ResizeObserver !== "undefined") {
      resizeObserver = new ResizeObserver(() => resizeAll());
    }
    initAll();
    renderAll();
  });

  // 主题切换：option 由调用方按 isDark 重算，这里负责批量 setOption。
  watch(isDark, () => renderAll());

  onBeforeUnmount(disposeAll);

  return { renderAll, renderOne, resizeAll, disposeAll };
}

import type { EChartsCoreOption } from "echarts/core";
import type {
  StatsErrorDistributionItem,
  StatsModelDistributionItem,
  StatsPoint,
} from "../types";
import { toTimeLabels } from "./format";

/**
 * 仪表盘 ECharts option 纯构造器。
 *
 * 与旧 `Dashboard.vue` 的渲染逻辑一一对应：输入（点/分布 + 主题 + 展示单位）确定后
 * option 完全确定，不依赖组件实例，便于单测。组件层只负责 setOption/dispose。
 */

export interface ChartThemeColors {
  textColor: string;
  splitLineColor: string;
  tooltipBg: string;
  tooltipBorder: string;
  tooltipText: string;
  pieBorderColor: string;
}

/** 深浅色主题下的图表配色（旧实现中的常量集中在这里）。 */
export function resolveChartTheme(isDark: boolean): ChartThemeColors {
  return {
    textColor: isDark ? "#94a3b8" : "#64748b",
    splitLineColor: isDark ? "rgba(255, 255, 255, 0.08)" : "rgba(0, 0, 0, 0.06)",
    tooltipBg: isDark ? "#1e232d" : "#ffffff",
    tooltipBorder: isDark ? "rgba(255, 255, 255, 0.12)" : "#e2e8f0",
    tooltipText: isDark ? "#f8fafc" : "#0f172a",
    pieBorderColor: isDark ? "#14171f" : "#ffffff",
  };
}

export interface DashboardLineChartInput {
  points: StatsPoint[];
  range: string;
  isDark: boolean;
}

export interface DashboardCostChartInput extends DashboardLineChartInput {
  currency: "CNY" | "USD";
}

export interface DashboardTokenChartInput extends DashboardLineChartInput {
  unit: "K" | "M";
}

interface AxisLabelOption {
  fontSize: number;
  color?: string;
  rotate?: number;
  formatter?: (value: number) => string;
}

interface LineChartBase {
  animation: boolean;
  grid: { top: number; right: number; bottom: number; left: number };
  tooltip: {
    trigger: string;
    axisPointer: { type: string };
    backgroundColor: string;
    borderColor: string;
    textStyle: { color: string };
  };
  xAxis: {
    type: string;
    data: string[];
    axisLabel: AxisLabelOption;
    axisTick: { show: boolean };
    axisLine: { lineStyle: { color: string } };
    boundaryGap: boolean;
  };
  yAxis: {
    type: string;
    axisLabel: AxisLabelOption;
    splitLine: { lineStyle: { color: string; type: string } };
  };
}

function buildLineChartBase(labels: string[], colors: ChartThemeColors): LineChartBase {
  return {
    animation: false,
    grid: { top: 32, right: 16, bottom: 28, left: 56 },
    tooltip: {
      trigger: "axis",
      axisPointer: { type: "line" },
      backgroundColor: colors.tooltipBg,
      borderColor: colors.tooltipBorder,
      textStyle: { color: colors.tooltipText },
    },
    xAxis: {
      type: "category",
      data: labels,
      axisLabel: { fontSize: 11, rotate: 0, color: colors.textColor },
      axisTick: { show: false },
      axisLine: { lineStyle: { color: colors.splitLineColor } },
      boundaryGap: false,
    },
    yAxis: {
      type: "value",
      axisLabel: { fontSize: 11, color: colors.textColor },
      splitLine: { lineStyle: { color: colors.splitLineColor, type: "dashed" } },
    },
  };
}

interface LineSeriesOptions {
  color?: string;
  connectNulls?: boolean;
}

function buildLineSeries(data: Array<number | null>, options: LineSeriesOptions = {}): Record<string, unknown> {
  return {
    type: "line",
    symbol: "none",
    smooth: false,
    connectNulls: options.connectNulls !== false,
    data,
    lineStyle: { width: 2 },
    itemStyle: options.color ? { color: options.color } : {},
    emphasis: { focus: "series" },
  };
}

interface AxisTooltipParam {
  axisValue?: string;
  value?: number | null;
}

function asOption(value: unknown): EChartsCoreOption {
  return value as EChartsCoreOption;
}

/** 消费趋势：按币种切换数据与轴/tooltip 精度。 */
export function buildCostChartOption(input: DashboardCostChartInput): EChartsCoreOption {
  const colors = resolveChartTheme(input.isDark);
  const labels = toTimeLabels(input.points, input.range);
  const base = buildLineChartBase(labels, colors);
  const isCNY = input.currency === "CNY";
  const data = input.points.map((point) =>
    isCNY ? (point.cost_cny ?? point.cost ?? 0) : (point.cost_usd ?? point.cost ?? 0),
  );
  const precision = data.some((value) => value > 1) ? 2 : 6;
  const symbol = isCNY ? "¥" : "$";

  return asOption({
    ...base,
    yAxis: {
      ...base.yAxis,
      axisLabel: { fontSize: 11, formatter: (value: number) => `${symbol}${value.toFixed(precision)}` },
    },
    tooltip: {
      ...base.tooltip,
      formatter: (params: AxisTooltipParam[]) => {
        const point = params[0];
        return `${point?.axisValue ?? ""}<br/>${symbol}${Number(point?.value ?? 0).toFixed(precision)}`;
      },
    },
    series: [buildLineSeries(data, { color: "#409EFF" })],
  });
}

/** Token 使用趋势：输出/缓存/输入三条线，按 K/M 单位换算。 */
export function buildTokenChartOption(input: DashboardTokenChartInput): EChartsCoreOption {
  const colors = resolveChartTheme(input.isDark);
  const labels = toTimeLabels(input.points, input.range);
  const base = buildLineChartBase(labels, colors);
  const divisor = input.unit === "M" ? 1_000_000 : 1000;
  const suffix = input.unit;
  const inputTokens = input.points.map((point) => (point.input_tokens || 0) / divisor);
  const cachedTokens = input.points.map((point) => (point.cached_tokens || 0) / divisor);
  const outputTokens = input.points.map((point) => (point.output_tokens || 0) / divisor);

  return asOption({
    ...base,
    legend: { top: 0, right: 0, textStyle: { fontSize: 11 } },
    yAxis: {
      ...base.yAxis,
      axisLabel: { fontSize: 11, formatter: (value: number) => `${value}${suffix}` },
    },
    series: [
      { ...buildLineSeries(inputTokens, { color: "#409EFF" }), name: "输入" },
      { ...buildLineSeries(cachedTokens, { color: "#67C23A" }), name: "缓存" },
      { ...buildLineSeries(outputTokens, { color: "#E6A23C" }), name: "输出" },
    ],
  });
}

/** 首字延迟趋势（ms，空点断开）。 */
export function buildTtftChartOption(input: DashboardLineChartInput): EChartsCoreOption {
  const colors = resolveChartTheme(input.isDark);
  const labels = toTimeLabels(input.points, input.range);
  const base = buildLineChartBase(labels, colors);
  const data = input.points.map((point) => (point.avg_ttft_ms != null ? point.avg_ttft_ms : null));

  return asOption({
    ...base,
    yAxis: {
      ...base.yAxis,
      axisLabel: { fontSize: 11, formatter: (value: number) => `${value}` },
    },
    tooltip: {
      ...base.tooltip,
      formatter: (params: AxisTooltipParam[]) => {
        const point = params[0];
        return point?.value != null ? `${point.axisValue}<br/>${point.value} ms` : `${point?.axisValue ?? ""}<br/>-`;
      },
    },
    series: [buildLineSeries(data, { connectNulls: false, color: "#F56C6C" })],
  });
}

/** 缓存命中率趋势（0-100%）。 */
export function buildCacheChartOption(input: DashboardLineChartInput): EChartsCoreOption {
  const colors = resolveChartTheme(input.isDark);
  const labels = toTimeLabels(input.points, input.range);
  const base = buildLineChartBase(labels, colors);
  const data = input.points.map((point) =>
    point.cache_hit_rate != null ? +(point.cache_hit_rate * 100).toFixed(2) : null,
  );

  return asOption({
    ...base,
    yAxis: {
      ...base.yAxis,
      min: 0,
      max: 100,
      axisLabel: { fontSize: 11, formatter: (value: number) => `${value}%` },
    },
    tooltip: {
      ...base.tooltip,
      formatter: (params: AxisTooltipParam[]) => {
        const point = params[0];
        return point?.value != null ? `${point.axisValue}<br/>${point.value}%` : `${point?.axisValue ?? ""}<br/>-`;
      },
    },
    series: [buildLineSeries(data, { connectNulls: false, color: "#67C23A" })],
  });
}

/** 每分钟请求趋势。 */
export function buildRpmChartOption(input: DashboardLineChartInput): EChartsCoreOption {
  const colors = resolveChartTheme(input.isDark);
  const labels = toTimeLabels(input.points, input.range);
  const base = buildLineChartBase(labels, colors);
  const data = input.points.map((point) => point.rpm || 0);

  return asOption({
    ...base,
    yAxis: {
      ...base.yAxis,
      axisLabel: { fontSize: 11, formatter: (value: number) => `${value}` },
    },
    series: [buildLineSeries(data, { color: "#909399" })],
  });
}

interface PieTooltipParam {
  name?: string;
  value?: number;
  percent?: number;
}

/** 请求模型分布（环形图）；无数据时显示空状态标题。 */
export function buildModelDistributionChartOption(
  distribution: StatsModelDistributionItem[],
  isDark: boolean,
): EChartsCoreOption {
  const colors = resolveChartTheme(isDark);
  if (distribution.length === 0) {
    return asOption({
      animation: false,
      title: {
        text: "暂无模型请求",
        left: "center",
        top: "center",
        textStyle: { fontSize: 13, color: colors.textColor, fontWeight: "normal" },
      },
      series: [],
    });
  }

  const data = distribution.map((item) => ({ name: item.model, value: item.count }));
  return asOption({
    animation: false,
    title: { show: false },
    tooltip: {
      trigger: "item",
      formatter: (params: PieTooltipParam) => `${params.name ?? "-"}<br/>${params.value ?? 0} 次 (${params.percent ?? 0}%)`,
      backgroundColor: colors.tooltipBg,
      borderColor: colors.tooltipBorder,
      textStyle: { color: colors.tooltipText },
    },
    legend: {
      type: "scroll",
      orient: "vertical",
      right: 0,
      top: 16,
      bottom: 16,
      textStyle: { fontSize: 11, color: colors.textColor },
    },
    series: [
      {
        type: "pie",
        radius: ["40%", "70%"],
        center: ["40%", "50%"],
        avoidLabelOverlap: true,
        itemStyle: { borderRadius: 6, borderColor: colors.pieBorderColor, borderWidth: 2 },
        label: { show: false },
        emphasis: { label: { show: true, fontSize: 13, fontWeight: "bold" } },
        data,
      },
    ],
  });
}

/** 错误分布（渠道 × 状态码堆叠柱状图）。 */
export function buildErrorDistributionChartOption(
  distribution: StatsErrorDistributionItem[],
  isDark: boolean,
): EChartsCoreOption {
  const colors = resolveChartTheme(isDark);
  if (distribution.length === 0) {
    return asOption({
      animation: false,
      title: {
        text: "暂无错误数据",
        left: "center",
        top: "center",
        textStyle: { fontSize: 13, color: colors.textColor, fontWeight: "normal" },
      },
    });
  }

  const channelNames = [...new Set(distribution.map((item) => item.channel_name || "未知渠道"))];
  const statusCodes = [...new Set(distribution.map((item) => item.status_code))].sort((left, right) => left - right);
  const palette = ["#F56C6C", "#E6A23C", "#909399", "#FEB019", "#7B61FF", "#5470C6", "#91CC75"];
  const series = statusCodes.map((code, index) => ({
    name: String(code),
    type: "bar",
    stack: "total",
    barMaxWidth: 32,
    itemStyle: { color: palette[index % palette.length] },
    data: channelNames.map((name) => {
      const item = distribution.find(
        (entry) => (entry.channel_name || "未知渠道") === name && entry.status_code === code,
      );
      return item ? item.count || 0 : 0;
    }),
  }));

  return asOption({
    animation: false,
    tooltip: {
      trigger: "axis",
      axisPointer: { type: "shadow" },
      backgroundColor: colors.tooltipBg,
      borderColor: colors.tooltipBorder,
      textStyle: { color: colors.tooltipText },
    },
    legend: { top: 0, right: 0, textStyle: { fontSize: 11, color: colors.textColor } },
    grid: { top: 36, right: 16, bottom: 28, left: 56 },
    xAxis: {
      type: "category",
      data: channelNames,
      axisLabel: { fontSize: 10, rotate: channelNames.length > 3 ? 20 : 0, color: colors.textColor },
      axisTick: { show: false },
      axisLine: { lineStyle: { color: colors.splitLineColor } },
    },
    yAxis: {
      type: "value",
      axisLabel: { fontSize: 11, color: colors.textColor },
      splitLine: { lineStyle: { type: "dashed", color: colors.splitLineColor } },
    },
    series,
  });
}

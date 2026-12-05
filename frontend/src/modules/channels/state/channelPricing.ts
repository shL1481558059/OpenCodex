import { effectiveChannelModel } from "@/modules/model-catalog/state/modelEditorState.js";
import { offPeakConfigured } from "@/modules/model-catalog/state/pricingOffPeak.js";
import { isPlainObject } from "./channelValues";
import type { ChannelModelInfoItem, JsonObject } from "../api/channels";

function asObject(value: unknown): JsonObject {
  return isPlainObject(value) ? value : {};
}

/** el-table 行 key：请求模型 + 上游模型。 */
export function channelPricingRowKey(row: ChannelModelInfoItem | null | undefined): string {
  return `${row?.request_model || ""}|${row?.upstream_model || ""}`;
}

/** 归一化模型匹配规则列表。 */
export function normalizeChannelMatchPatternList(values: unknown): string[] {
  const source = Array.isArray(values) ? values : [values];
  return [...new Set(source.map((value) => String(value || "").trim()).filter(Boolean))];
}

/** 模型匹配规则列表（兼容 match_patterns / match_pattern）。 */
export function channelMatchPatternList(model: unknown): string[] {
  const source = asObject(model);
  const patterns = normalizeChannelMatchPatternList(source.match_patterns);
  return patterns.length > 0 ? patterns : normalizeChannelMatchPatternList(source.match_pattern);
}

/** Catalog 来源文案：渠道覆盖 -> 全局 -> 默认。 */
export function catalogSourceLabel(row: ChannelModelInfoItem | null | undefined): string {
  if (Object.keys(asObject(asObject(row?.override_model).catalog)).length > 0) {
    return "渠道";
  }
  if (Object.keys(asObject(asObject(row?.global_model).catalog)).length > 0) {
    return "全局";
  }
  return "默认";
}

/** 渠道模型信息行的展示文案（供应商 / 模型 / 匹配规则）。 */
export function formatChannelPricingModel(row: ChannelModelInfoItem | null | undefined): string {
  const model = effectiveChannelModel(row) as JsonObject | null;
  if (!model) {
    return "-";
  }

  const provider = String(model.provider_name || model.provider_code || "");
  const name = model.display_name && model.display_name !== model.model_key
    ? `${model.model_key} / ${model.display_name}`
    : model.model_key;
  const patterns = row?.override_model
    ? channelMatchPatternList(row.override_model)
    : channelMatchPatternList(row?.request_model);
  const match = patterns.length > 0 ? `（${patterns.join(" / ")}）` : "";
  return provider ? `${provider} / ${name}${match}` : `${name}${match}`;
}

/** 上下文窗口展示。 */
export function contextWindowSummary(model: unknown): string {
  const source = asObject(model);
  const catalog = asObject(source.catalog);
  const capabilities = asObject(source.capabilities);
  const catalogWindow = Number(catalog.context_window || 0);
  const capabilityWindow = Number(capabilities.context_window || 0);
  const window = catalogWindow || capabilityWindow;
  return window > 0 ? window.toLocaleString() : "未设置";
}

/** 计费规则摘要（峰谷价 / 窗口档 / 按次）。 */
export function pricingRuleSummary(model: unknown, item: string): string {
  const source = asObject(model);
  const pricing = asObject(source.pricing);
  const rules = Array.isArray(pricing.rules) ? pricing.rules : [];
  const rule = rules.map(asObject).find((entry) => entry.billing_item === item && entry.enabled !== false);
  if (!rule) return "-";
  const offPeak = offPeakConfigured(pricing) && rule.off_peak_enabled === true;
  if (rule.billing_mode === "tiered_tokens") return offPeak ? "窗口档（峰/谷）" : "窗口档";
  const suffix = rule.billing_mode === "per_request" ? " / 次" : "";
  const peakPrice = `${formatPrice(rule.unit_price)}${suffix}`;
  return offPeak
    ? `${peakPrice} 峰 / ${formatPrice(rule.off_peak_unit_price)} 谷`
    : peakPrice;
}

/** 价格展示（整数原样，小数去掉多余 0）。 */
export function formatPrice(value: unknown): string {
  const number = Number(value || 0);
  return Number.isInteger(number) ? String(number) : String(Number(number.toFixed(8)));
}

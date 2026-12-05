import { offPeakConfigured } from "./pricingOffPeak.js";

/**
 * 模型目录的纯展示 / 校验转换。
 *
 * 从页面模板与事件处理器中抽出，保持输出文案与重构前完全一致，便于单测覆盖。
 */

export const MODEL_MATCH_TYPE_LABELS: Record<string, string> = {
  exact: "精确",
  prefix: "前缀",
  suffix: "后缀",
  contains: "包含",
};

export interface ModelPricingRuleLike {
  billing_item?: string;
  billing_mode?: string;
  unit_price?: number | string | null;
  off_peak_enabled?: boolean;
  off_peak_unit_price?: number | string | null;
  enabled?: boolean;
}

export interface ModelPricingLike {
  time_zone?: string;
  off_peak_windows?: unknown[];
  rules?: ModelPricingRuleLike[] | null;
}

export interface ModelInfoLike {
  match_pattern?: string | null;
  match_patterns?: string[] | null;
  pricing?: ModelPricingLike | null;
}

export interface ProviderLike {
  sort_order?: number | string | null;
}

export interface ProviderDraftLike {
  code?: unknown;
  name?: unknown;
}

export function formatModelMatchType(value: string | null | undefined): string {
  return (value && MODEL_MATCH_TYPE_LABELS[value]) || value || "-";
}

export function normalizeModelMatchPatternList(values: unknown): string[] {
  const source = Array.isArray(values) ? values : [values];
  return [...new Set(source.map((value) => String(value || "").trim()).filter(Boolean))];
}

/** 匹配键优先取数组字段，缺失时兼容旧的单值字段。 */
export function modelMatchPatternList(model: ModelInfoLike | null | undefined): string[] {
  const patterns = normalizeModelMatchPatternList(model?.match_patterns);
  return patterns.length > 0 ? patterns : normalizeModelMatchPatternList(model?.match_pattern);
}

export function formatModelPrice(value: unknown): string {
  return Number(value || 0).toLocaleString(undefined, {
    minimumFractionDigits: 0,
    maximumFractionDigits: 8,
  });
}

/** 列表「输入/输出/缓存写/缓存读」价格摘要。 */
export function modelPricingSummary(model: ModelInfoLike | null | undefined, item: string): string {
  const rule = (model?.pricing?.rules || []).find(
    (entry) => entry.billing_item === item && entry.enabled !== false,
  );
  if (!rule) return "-";
  const offPeak = offPeakConfigured(model?.pricing) && rule.off_peak_enabled === true;
  if (rule.billing_mode === "tiered_tokens") return offPeak ? "窗口档（峰/谷）" : "窗口档";
  const suffix = rule.billing_mode === "per_request" ? " / 次" : "";
  const peakPrice = `${formatModelPrice(rule.unit_price)}${suffix}`;
  return offPeak
    ? `${peakPrice} 峰 / ${formatModelPrice(rule.off_peak_unit_price)} 谷`
    : peakPrice;
}

export function normalizeProviderCode(value: unknown): string {
  return String(value || "").trim().toLowerCase();
}

export function nextProviderSortOrder(providers: readonly ProviderLike[] | null | undefined): number {
  const maxSort = (providers || []).reduce(
    (max, provider) => Math.max(max, Number(provider?.sort_order || 0)),
    0,
  );
  return maxSort + 10;
}

/** 供应商表单校验；返回归一化后的 code/name，非法时抛出与旧实现一致的中文文案。 */
export function validateProviderDraft(draft: ProviderDraftLike): { code: string; name: string } {
  const code = normalizeProviderCode(draft.code);
  const name = String(draft.name ?? "").trim();
  if (!code) throw new Error("供应商编码不能为空");
  if (!/^[a-z0-9._-]+$/.test(code)) {
    throw new Error("供应商编码仅支持字母、数字、点、下划线和连字符");
  }
  if (!name) throw new Error("显示名称不能为空");
  return { code, name };
}

export interface CatalogImportLike {
  phase?: string;
  origin?: string;
  document?: unknown;
  overwriteConfirmed?: boolean;
}

export function catalogImportDialogTitle(origin: string | null | undefined): string {
  if (origin === "sync") return "同步最新模型";
  if (origin === "overwrite") return "覆盖已有模型";
  return "导入模型目录";
}

export interface CandidateSyncResultLike {
  models?: { created?: number } | null;
  created_model_keys?: string[] | null;
}

/** 增量同步预检没有任何新增模型时，直接提示「已是最新」并关闭对话框。 */
export function isSyncUpToDate(result: CandidateSyncResultLike | null | undefined): boolean {
  if (!result) return false;
  const created = Number(result.models?.created || 0);
  const createdKeys = Array.isArray(result.created_model_keys) ? result.created_model_keys : [];
  return created === 0 && createdKeys.length === 0;
}

/** 确认导入的前置条件：预览态 + 文件已解析 + 覆盖模式已勾选确认。 */
export function canConfirmCatalogImport(state: CatalogImportLike | null | undefined): boolean {
  if (!state || state.phase !== "preview") return false;
  if (state.origin === "file" && !state.document) return false;
  if (state.origin === "overwrite" && !state.overwriteConfirmed) return false;
  return true;
}

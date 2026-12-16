import type { ModelCatalogImportResult } from "./api/modelCatalog";

/**
 * 模型目录的页面级类型：编辑草稿、供应商草稿、导入状态机状态。
 *
 * 这些结构由 `state/*.js` 的纯函数产出/推进，这里只声明边界类型，
 * 供组合式逻辑与页面共享。
 */

export interface OffPeakWindowDraft {
  start: string;
  end: string;
  days: number[];
}

export interface ModelEditorTierDraft {
  up_to: number | null;
  unit_price: number | null;
}

export interface ModelEditorPricingRuleDraft {
  billing_item: string;
  billing_mode: string;
  unit_price: number | null;
  tiers: ModelEditorTierDraft[];
  off_peak_enabled: boolean;
  off_peak_unit_price: number | null;
  off_peak_tiers: ModelEditorTierDraft[];
  enabled: boolean;
}

export interface ModelEditorPricingDraft {
  currency: string;
  enabled: boolean;
  time_zone: string;
  off_peak_windows: OffPeakWindowDraft[];
  rules: ModelEditorPricingRuleDraft[];
}

/** 全局模型编辑器草稿（渠道模型编辑复用同一结构，额外带 request/upstream 字段）。 */
export interface ModelEditorDraft {
  id: string | null;
  provider_code: string;
  model_key: string;
  display_name: string;
  description: string;
  match_type: string;
  match_pattern: string;
  match_patterns: string[];
  enabled: boolean;
  /** 工厂已归一化这两个编辑字段，其他能力扩展仍原样保留。 */
  capabilities: Record<string, unknown> & {
    supports_image: boolean;
    context_window: number | null;
  };
  /** 打开编辑器时的上下文窗口；只用于判断表单是否改动，不随接口提交。 */
  context_window_baseline: number;
  agent_simulation: string;
  pricing: ModelEditorPricingDraft;
  request_model?: string;
  upstream_model?: string;
}

export interface ProviderDraft {
  id: string | null;
  code: string;
  name: string;
  sort_order: number;
  enabled: boolean;
}

export type ModelCatalogImportPhase = "idle" | "loading" | "confirm" | "preview" | "done" | "error";
export type ModelCatalogImportOrigin = "file" | "sync" | "overwrite";

/** 导入 / 同步对话框状态机（与 state/modelCatalogImportState.js 的字段一一对应）。 */
export interface ModelCatalogImportState {
  phase: ModelCatalogImportPhase;
  fileName: string;
  document: Record<string, unknown> | null;
  dryRun: ModelCatalogImportResult | null;
  errors: string[];
  confirmed: boolean;
  preview: boolean;
  origin: ModelCatalogImportOrigin;
  overwriteConfirmed: boolean;
}

import { request } from "@/shared/http/client";

/**
 * 模型目录领域 API。
 *
 * 只负责 URL / 参数 / 返回类型，一个端点一个函数；页面与组合式逻辑不再接收
 * `api` 函数 prop。所有可被下一次动作替代的读取请求都接受 `AbortSignal`。
 */

/** 模型供应商（/model-providers 列表项）。 */
export interface ModelProvider {
  id: string;
  code: string;
  name: string;
  enabled: boolean;
  sort_order: number;
  source?: string;
  created_at?: number;
  updated_at?: number;
}

export interface ModelProviderListResponse {
  providers: ModelProvider[];
}

export interface ModelProviderResponsePayload {
  provider: ModelProvider;
}

export interface ModelProviderUpsertPayload {
  code: string;
  name: string;
  enabled: boolean;
  sort_order: number;
}

/** 峰谷时段窗口（IANA 时区下的本地时间）。 */
export interface PricingOffPeakWindow {
  start: string;
  end: string;
  days: number[];
}

export interface ModelPricingTier {
  up_to: number | null;
  unit_price: number;
}

export interface ModelPricingRule {
  id?: string;
  billing_item: string;
  billing_mode: string;
  unit_price: number;
  tiers: ModelPricingTier[];
  off_peak_enabled: boolean;
  off_peak_unit_price: number;
  off_peak_tiers: ModelPricingTier[];
  enabled: boolean;
}

export interface ModelPricingPlan {
  id?: string;
  model_info_id?: string | null;
  channel_model_info_id?: string | null;
  channel_id?: string | null;
  currency: string;
  time_zone: string;
  off_peak_windows: PricingOffPeakWindow[];
  enabled: boolean;
  source?: string;
  rules: ModelPricingRule[];
  created_at?: number;
  updated_at?: number;
}

/** 全局模型信息（/model-infos 列表项）。 */
export interface ModelInfo {
  id: string;
  scope?: string;
  provider_id?: string;
  provider_code: string;
  provider_name: string;
  channel_id?: string | null;
  model_key: string;
  display_name: string;
  description?: string;
  match_type: string;
  match_pattern: string;
  match_patterns: string[];
  catalog: Record<string, unknown>;
  capabilities: Record<string, unknown>;
  enabled: boolean;
  source?: string;
  pricing: ModelPricingPlan | null;
  created_at?: number;
  updated_at?: number;
}

export interface ModelInfoListResponse {
  models: ModelInfo[];
}

export interface ModelInfoResponsePayload {
  model: ModelInfo;
}

export interface ModelInfoListParams {
  query?: string;
  provider?: string;
  enabled?: boolean;
}

/**
 * 新建 / 更新模型的提交载荷。
 *
 * 字段由 `state/modelEditorState.js` 的纯函数产出（草稿 -> 载荷），这里只声明
 * 结构边界，避免把编辑器内部字段泄漏到 API 层。
 */
export type ModelInfoUpsertPayload = Record<string, unknown>;

export type ModelBatchAction = "enable" | "disable" | "delete";

export interface ModelBatchActionResult {
  action: string;
  updated_ids: string[];
  deleted_ids: string[];
  errors: string[];
}

export type ModelCatalogSyncMode = "incremental" | "overwrite";

export interface ModelCatalogImportCounts {
  created: number;
  updated: number;
  unchanged: number;
}

/** 导入 / 同步（dry run 与正式写入共用）结果。 */
export interface ModelCatalogImportResult {
  dry_run: boolean;
  mode?: string | null;
  providers: ModelCatalogImportCounts;
  models: ModelCatalogImportCounts;
  skipped: number;
  created_model_keys: string[];
  skipped_model_keys: string[];
  overwritten_model_keys: string[];
  pricing_deleted: number;
  error_count: number;
  errors: string[];
}

/** 导入 / 导出文件文档（由 state/modelCatalogImportState.js 校验并归一化）。 */
export interface ModelCatalogTransferDocument {
  type: string;
  version: number;
  exported_at?: string;
  providers: Record<string, unknown>[];
  models: Record<string, unknown>[];
}

export function listModelProviders(includeDisabled = false, signal?: AbortSignal): Promise<ModelProviderListResponse> {
  return request<ModelProviderListResponse>("/model-providers", { query: { includeDisabled }, signal });
}

export function createModelProvider(
  payload: ModelProviderUpsertPayload,
  signal?: AbortSignal,
): Promise<ModelProviderResponsePayload> {
  return request<ModelProviderResponsePayload>("/model-providers", { method: "POST", body: payload, signal });
}

export function updateModelProvider(
  id: string,
  payload: ModelProviderUpsertPayload,
  signal?: AbortSignal,
): Promise<ModelProviderResponsePayload> {
  return request<ModelProviderResponsePayload>(`/model-providers/${id}`, { method: "PATCH", body: payload, signal });
}

export function deleteModelProvider(id: string, signal?: AbortSignal): Promise<ModelProviderResponsePayload> {
  return request<ModelProviderResponsePayload>(`/model-providers/${id}`, { method: "DELETE", signal });
}

export function listModelInfos(params: ModelInfoListParams = {}, signal?: AbortSignal): Promise<ModelInfoListResponse> {
  return request<ModelInfoListResponse>("/model-infos", {
    query: { query: params.query, provider: params.provider, enabled: params.enabled },
    signal,
  });
}

export function getModelInfo(id: string, signal?: AbortSignal): Promise<ModelInfoResponsePayload> {
  return request<ModelInfoResponsePayload>(`/model-infos/${id}`, { signal });
}

export function createModelInfo(
  payload: ModelInfoUpsertPayload,
  signal?: AbortSignal,
): Promise<ModelInfoResponsePayload> {
  return request<ModelInfoResponsePayload>("/model-infos", { method: "POST", body: payload, signal });
}

export function updateModelInfo(
  id: string,
  payload: ModelInfoUpsertPayload,
  signal?: AbortSignal,
): Promise<ModelInfoResponsePayload> {
  return request<ModelInfoResponsePayload>(`/model-infos/${id}`, { method: "PATCH", body: payload, signal });
}

export function deleteModelInfo(id: string, signal?: AbortSignal): Promise<ModelInfoResponsePayload> {
  return request<ModelInfoResponsePayload>(`/model-infos/${id}`, { method: "DELETE", signal });
}

export function batchModelInfos(
  action: ModelBatchAction,
  ids: string[],
  signal?: AbortSignal,
): Promise<ModelBatchActionResult> {
  return request<ModelBatchActionResult>("/model-infos/batch", { method: "POST", body: { action, ids }, signal });
}

export function exportModelCatalog(signal?: AbortSignal): Promise<ModelCatalogTransferDocument> {
  return request<ModelCatalogTransferDocument>("/model-catalog/export", { signal });
}

export function importModelCatalog(
  document: ModelCatalogTransferDocument,
  dryRun = false,
  signal?: AbortSignal,
): Promise<ModelCatalogImportResult> {
  return request<ModelCatalogImportResult>("/model-catalog/import", {
    method: "POST",
    query: { dryRun },
    body: document,
    signal,
  });
}

export function syncModelCatalog(
  mode: ModelCatalogSyncMode,
  dryRun = true,
  signal?: AbortSignal,
): Promise<ModelCatalogImportResult> {
  return request<ModelCatalogImportResult>("/model-catalog/sync", {
    method: "POST",
    query: { mode, dryRun },
    signal,
  });
}

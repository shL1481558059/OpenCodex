import { request } from "@/shared/http/client";

/** 通用 JSON 对象；渠道 headers/compat 的具体结构由后端与表单共同决定。 */
export type JsonObject = Record<string, unknown>;

/** 渠道模型映射（请求模型 -> 上游模型）。 */
export interface ChannelModelMapping {
  model: string;
  upstream_model: string;
}

/** 后端返回的渠道配置（GET /channels、GET /channels/{id}）。 */
export interface Channel {
  owner_username: string;
  id: string;
  name: string;
  group_name: string;
  type: string;
  baseurl: string;
  apikey: string;
  auth_mode: string;
  headers: JsonObject;
  timeout_seconds: number;
  circuit_break_duration_seconds: number;
  retry_count: number;
  priority: number;
  capacity: number | null;
  active_requests: number;
  compat: JsonObject;
  models: ChannelModelMapping[];
  enabled: boolean;
  health_status: string;
  [key: string]: unknown;
}

/** 新建/更新渠道的请求体（POST /channels、PUT /channels/{id}）。 */
export interface ChannelSavePayload {
  owner_username?: string;
  id: string;
  name: string;
  group_name?: string;
  type: string;
  baseurl: string;
  apikey?: string;
  auth_mode?: string;
  headers?: JsonObject;
  timeout_seconds?: number;
  circuit_break_duration_seconds?: number;
  retry_count?: number;
  priority?: number;
  capacity?: number | null;
  enabled?: boolean;
  models?: ChannelModelMapping[];
  compat?: JsonObject;
  [key: string]: unknown;
}

/** GET /channels 响应。 */
export interface ChannelListResponse {
  channels: Channel[];
}

/** PATCH /channels/batch 请求体。 */
export interface ChannelBatchUpdatePayload {
  channel_ids: string[];
  patch: JsonObject;
}

/** PATCH /channels/batch 响应。 */
export interface ChannelBatchUpdateResult {
  updated_ids?: string[];
  count?: number;
}

/** DELETE /channels/{id} 响应。 */
export interface ChannelDeleteResult {
  deleted?: boolean;
  id?: string;
}

/** 渠道运行时快照（SSE runtime 事件与 GET /channels/runtime）。 */
export interface ChannelRuntimeSnapshot {
  id: string;
  active_requests?: number;
  health_status?: string;
  capacity?: number | null;
  enabled?: boolean;
  [key: string]: unknown;
}

/** 渠道运行时快照列表响应。 */
export interface ChannelRuntimeListResponse {
  channels?: ChannelRuntimeSnapshot[];
}

/** 模型供应商（渠道定价编辑器只读依赖 /model-providers）。 */
export interface ModelProvider {
  id?: string;
  code?: string;
  name?: string;
  [key: string]: unknown;
}

/** GET /model-providers 响应。 */
export interface ModelProviderListResponse {
  providers: ModelProvider[];
}

/** 渠道模型信息行（GET /channels/{id}/model-infos）。 */
export interface ChannelModelInfoItem {
  request_model: string;
  upstream_model?: string;
  overridden?: boolean;
  global_model?: JsonObject | null;
  override_model?: (JsonObject & { id?: string }) | null;
  [key: string]: unknown;
}

/** GET /channels/{id}/model-infos 响应。 */
export interface ChannelModelInfoListResponse {
  channel_id?: string;
  channel_name?: string;
  models?: ChannelModelInfoItem[];
}

/** POST /discover-models 响应。 */
export interface DiscoverModelsResponse {
  models?: string[];
  raw?: JsonObject;
  duration_ms?: number;
}

/** GET /channels（按当前用户权限返回可见渠道）。 */
export function listChannels(signal?: AbortSignal): Promise<ChannelListResponse> {
  return request("/channels", { signal });
}

/** GET /channels/{id}。 */
export function getChannel(id: string, signal?: AbortSignal): Promise<Channel> {
  return request(`/channels/${id}`, { signal });
}

/** POST /channels。 */
export function createChannel(payload: ChannelSavePayload, signal?: AbortSignal): Promise<Channel> {
  return request("/channels", { method: "POST", body: payload, signal });
}

/** PUT /channels/{id}。 */
export function updateChannel(
  id: string,
  payload: ChannelSavePayload,
  signal?: AbortSignal
): Promise<Channel> {
  return request(`/channels/${id}`, { method: "PUT", body: payload, signal });
}

/** PATCH /channels/batch（批量编辑低风险字段）。 */
export function batchUpdateChannels(
  payload: ChannelBatchUpdatePayload,
  signal?: AbortSignal
): Promise<ChannelBatchUpdateResult> {
  return request("/channels/batch", { method: "PATCH", body: payload, signal });
}

/** DELETE /channels/{id}。 */
export function deleteChannel(id: string, signal?: AbortSignal): Promise<ChannelDeleteResult> {
  return request(`/channels/${id}`, { method: "DELETE", signal });
}

/** POST /channels/bulk-import（导入渠道配置）。 */
export function bulkImportChannels(channels: unknown[], signal?: AbortSignal): Promise<unknown> {
  return request("/channels/bulk-import", { method: "POST", body: { channels }, signal });
}

/** POST /channels/{id}/reset-health（重置熔断/降级状态）。 */
export function resetChannelHealth(id: string, signal?: AbortSignal): Promise<unknown> {
  return request(`/channels/${id}/reset-health`, { method: "POST", body: {}, signal });
}

/**
 * POST /discover-models（用当前表单里的渠道草稿探测上游模型）。
 * 只读依赖：渠道编辑抽屉使用该接口发现模型。
 */
export function discoverChannelModels(
  payload: JsonObject,
  signal?: AbortSignal
): Promise<DiscoverModelsResponse> {
  return request("/discover-models", { method: "POST", body: payload, signal });
}

/** GET /model-providers（渠道定价编辑器选择默认供应商）。 */
export function listModelProviders(signal?: AbortSignal): Promise<ModelProviderListResponse> {
  return request("/model-providers", { signal });
}

/** GET /channels/{channelId}/model-infos。 */
export function getChannelModelInfos(
  channelId: string,
  signal?: AbortSignal
): Promise<ChannelModelInfoListResponse> {
  return request(`/channels/${channelId}/model-infos`, { signal });
}

/** PUT /channels/{channelId}/model-infos（覆盖渠道级模型信息）。 */
export function upsertChannelModelInfo(
  channelId: string,
  payload: JsonObject,
  signal?: AbortSignal
): Promise<unknown> {
  return request(`/channels/${channelId}/model-infos`, { method: "PUT", body: payload, signal });
}

/** DELETE /channels/{channelId}/model-infos/{id}（恢复为全局模型信息）。 */
export function restoreChannelModelInfo(
  channelId: string,
  id: string,
  signal?: AbortSignal
): Promise<unknown> {
  return request(`/channels/${channelId}/model-infos/${id}`, { method: "DELETE", signal });
}

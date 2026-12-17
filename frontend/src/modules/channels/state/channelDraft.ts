import { applyChannelTypeContract, buildImagesCompat, isImagesChannel } from "./channelImagesState.js";
import {
  isPlainObject,
  normalizeCapacityValue,
  normalizeGroupNameText,
  normalizeModels,
  normalizePriorityValue
} from "./channelValues";
import type { Channel, ChannelModelMapping, ChannelSavePayload, JsonObject } from "../api/channels";

/** Element Plus 的 el-select 把空字符串当作「未选择」，UI 内部用非空哨兵表示自动策略。 */
export const MULTI_AGENT_V2_AUTO = "auto";

/** 渠道编辑抽屉里的兼容性配置草稿（UI 用字符串编辑 map/list）。 */
export interface CompatTexts {
  enable_apply_patch_prompt_compat: boolean;
  preserve_thinking_history: boolean;
  map_developer_to_system: boolean;
  rename_params: string;
  drop_params: string;
  drop_tool_types: string;
  force_params: string;
  default_params: string;
  unsupported_params: string;
  images_api_dialect: string;
  multi_agent_v2_mode: string;
  ws_mode: string;
}

/** 渠道编辑抽屉的表单草稿。 */
export interface ChannelDraft {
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
  compat: JsonObject;
  models: ChannelModelMapping[];
  enabled: boolean;
}

/** 新建渠道时的默认草稿。 */
export function defaultChannel(priority = 0): ChannelDraft {
  return {
    owner_username: "",
    id: "",
    name: "",
    group_name: "",
    type: "chat",
    baseurl: "",
    apikey: "",
    auth_mode: "config",
    headers: {},
    timeout_seconds: 120,
    circuit_break_duration_seconds: 0,
    retry_count: 3,
    priority,
    capacity: 3,
    compat: {},
    models: [],
    enabled: true
  };
}

/** 把服务端渠道对象转换为可编辑草稿（保留默认值兜底）。 */
export function toChannelDraft(channel: Partial<Channel> | ChannelDraft): ChannelDraft {
  const fallback = defaultChannel(normalizePriorityValue(channel.priority));
  return {
    owner_username: String(channel.owner_username || fallback.owner_username),
    id: String(channel.id || fallback.id),
    name: String(channel.name || fallback.name),
    group_name: String(channel.group_name ?? fallback.group_name),
    type: String(channel.type || fallback.type),
    baseurl: String(channel.baseurl || fallback.baseurl),
    apikey: String(channel.apikey || fallback.apikey),
    auth_mode: String(channel.auth_mode || fallback.auth_mode),
    headers: isPlainObject(channel.headers) ? channel.headers : {},
    timeout_seconds: Number(channel.timeout_seconds ?? fallback.timeout_seconds),
    circuit_break_duration_seconds: Number(channel.circuit_break_duration_seconds ?? 0),
    retry_count: Number(channel.retry_count ?? fallback.retry_count),
    priority: normalizePriorityValue(channel.priority),
    capacity: normalizeCapacityValue(channel.capacity),
    compat: isPlainObject(channel.compat) ? channel.compat : {},
    models: normalizeModels(channel.models),
    enabled: channel.enabled !== false
  };
}

/** 把服务端 compat 对象转换为 UI 草稿文本。 */
export function createCompatTexts(compat: JsonObject | null | undefined = {}): CompatTexts {
  const source = compat || {};
  return {
    enable_apply_patch_prompt_compat: source.enable_apply_patch_prompt_compat === true,
    preserve_thinking_history: source.preserve_thinking_history === true,
    map_developer_to_system: source.map_developer_to_system === true,
    rename_params: formatAssignmentMap(source.rename_params),
    drop_params: formatStringList(source.drop_params),
    drop_tool_types: formatStringList(source.drop_tool_types),
    force_params: formatAssignmentMap(source.force_params),
    default_params: formatAssignmentMap(source.default_params),
    unsupported_params: formatStringList(source.unsupported_params),
    images_api_dialect: String(source.images_api_dialect || "openai"),
    multi_agent_v2_mode: String(source.multi_agent_v2_mode || MULTI_AGENT_V2_AUTO),
    ws_mode: String(source.ws_mode || "auto")
  };
}

/** 强制「图片渠道」的类型契约（retry_count=0、方言默认 openai）。 */
export function handleChannelTypeChange(draft: ChannelDraft, compatTexts: CompatTexts): void {
  applyChannelTypeContract(draft, compatTexts);
}

/** 校验草稿；返回中文错误文案，通过时返回 null。 */
export function validateChannelDraft(draft: ChannelDraft): string | null {
  const name = (draft.name || "").trim();
  if (!name) {
    return "请填写渠道名称";
  }
  const type = draft.type || "";
  if (!["responses", "chat", "messages", "images"].includes(type)) {
    return "请选择有效的服务类型";
  }
  const baseurl = (draft.baseurl || "").trim();
  if (!baseurl) {
    return "请填写 Base URL";
  }
  if (!/^https?:\/\//i.test(baseurl)) {
    return "Base URL 必须以 http:// 或 https:// 开头";
  }
  const authMode = draft.auth_mode || "config";
  if (authMode === "config" && !draft.apikey) {
    return "认证方式为“配置 Key”时必须填写 API Key";
  }
  const capacity = normalizeCapacityValue(draft.capacity);
  if (capacity === null || !Number.isInteger(capacity) || capacity <= 0) {
    return "容量必须是正整数";
  }
  const priority = normalizePriorityValue(draft.priority);
  if (!Number.isInteger(priority) || priority < 0) {
    return "优先级必须是大于等于 0 的整数";
  }
  const timeout = Number(draft.timeout_seconds || 0);
  if (!Number.isInteger(timeout) || timeout <= 0) {
    return "超时秒数必须是正整数";
  }
  return null;
}

/** 用草稿构建保存请求体（会抛错：请求头 JSON、数字字段非法等）。 */
export function buildChannelFromDraft(
  draft: ChannelDraft,
  compatTexts: CompatTexts,
  headersText: string
): ChannelSavePayload {
  const headers = parseJsonText(headersText || "{}", "请求头");
  if (!headers || typeof headers !== "object" || Array.isArray(headers)) {
    throw new Error("请求头必须是 JSON 对象");
  }
  const priority = normalizePriorityValue(draft.priority);
  const capacity = normalizeCapacityValue(draft.capacity);
  if (!Number.isInteger(priority) || priority < 0) {
    throw new Error("优先级必须是大于等于 0 的整数");
  }
  if (capacity === null || !Number.isInteger(capacity) || capacity <= 0) {
    throw new Error("容量必须是正整数");
  }
  const id = ensureChannelId(draft.id, draft.name);
  return {
    owner_username: draft.owner_username || undefined,
    id,
    name: draft.name.trim(),
    group_name: normalizeGroupNameText(draft.group_name),
    type: draft.type,
    baseurl: draft.baseurl.trim(),
    apikey: draft.apikey,
    auth_mode: draft.auth_mode,
    headers: headers as JsonObject,
    timeout_seconds: Number(draft.timeout_seconds || 120),
    circuit_break_duration_seconds: Number(draft.circuit_break_duration_seconds ?? 0),
    retry_count: isImagesChannel(draft) ? 0 : Number(draft.retry_count ?? 3),
    priority,
    capacity,
    enabled: draft.enabled === true,
    models: normalizeModels(draft.models).filter((item) => item.model),
    compat: buildCompatPayload(draft, compatTexts)
  };
}

/** 构建 compat 请求字段（按渠道类型裁剪不支持的键）。 */
export function buildCompatPayload(draft: ChannelDraft, compatTexts: CompatTexts): JsonObject {
  const compat: JsonObject = {
    enable_apply_patch_prompt_compat: supportsApplyPatchPromptCompat(draft.type)
      ? compatTexts.enable_apply_patch_prompt_compat === true
      : false,
    preserve_thinking_history: supportsPreserveThinkingHistory(draft.type)
      ? compatTexts.preserve_thinking_history === true
      : false,
    rename_params: parseAssignmentMap(compatTexts.rename_params, false),
    drop_params: parseStringList(compatTexts.drop_params),
    drop_tool_types: parseStringList(compatTexts.drop_tool_types),
    force_params: parseAssignmentMap(compatTexts.force_params, true),
    default_params: parseAssignmentMap(compatTexts.default_params, true),
    unsupported_params: parseStringList(compatTexts.unsupported_params)
  };
  const multiAgentV2Mode = compatTexts.multi_agent_v2_mode;
  if (supportsMapDeveloperToSystem(draft.type)) {
    compat.map_developer_to_system = compatTexts.map_developer_to_system === true;
  }
  if (!isImagesChannel(draft) && multiAgentV2Mode && multiAgentV2Mode !== MULTI_AGENT_V2_AUTO) {
    compat.multi_agent_v2_mode = multiAgentV2Mode;
  }
  if (draft.type === "responses" && compatTexts.ws_mode && compatTexts.ws_mode !== "auto") {
    compat.ws_mode = compatTexts.ws_mode;
  }
  if (isImagesChannel(draft)) {
    return buildImagesCompat({
      ...compat,
      images_api_dialect: compatTexts.images_api_dialect
    }) as JsonObject;
  }
  for (const key of Object.keys(compat)) {
    const value = compat[key];
    if ((Array.isArray(value) && value.length === 0) || (isPlainObject(value) && Object.keys(value).length === 0)) {
      delete compat[key];
    }
  }
  return compat;
}

/** chat/messages 渠道支持 apply_patch 提示词兼容。 */
export function supportsApplyPatchPromptCompat(channelType: string): boolean {
  return channelType === "chat" || channelType === "messages";
}

/** chat/messages 渠道支持回传思考历史。 */
export function supportsPreserveThinkingHistory(channelType: string): boolean {
  return channelType === "chat" || channelType === "messages";
}

/** 仅 chat 上游需要设置 developer 角色回退策略。 */
export function supportsMapDeveloperToSystem(channelType: string): boolean {
  return channelType === "chat";
}

/** 用保存请求体构建「发现模型」请求（后端按草稿探测上游）。 */
export function buildChannelTestPayload(channel: ChannelSavePayload): JsonObject {
  return {
    id: channel.id,
    name: channel.name,
    type: channel.type,
    baseurl: channel.baseurl,
    apikey: channel.apikey,
    auth_mode: channel.auth_mode,
    headers: channel.headers || {},
    timeout_seconds: Number(channel.timeout_seconds || 120),
    retry_count: Number(channel.retry_count ?? 3),
    priority: Number(channel.priority ?? 0),
    capacity: normalizeCapacityValue(channel.capacity),
    compat: channel.compat || {},
    models: channel.models || [],
    enabled: channel.enabled !== false,
    model: "",
    input: "你好",
    max_output_tokens: 256
  };
}

/** 生成渠道 id：已有 id 直接使用，否则由名称 slug + 随机后缀生成。 */
export function ensureChannelId(id: unknown, name: unknown): string {
  const normalizedId = String(id || "").trim();
  if (normalizedId) {
    return normalizedId;
  }

  return `${slugifyChannelName(name) || "channel"}-${randomChannelSuffix()}`;
}

/** 渠道名称转 slug。 */
export function slugifyChannelName(name: unknown): string {
  return String(name || "")
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/^-+|-+$/g, "")
    .slice(0, 24);
}

/** 随机 id 后缀。 */
export function randomChannelSuffix(): string {
  return Math.random().toString(36).slice(2, 8);
}

function parseJsonText(text: string, label: string): unknown {
  try {
    return JSON.parse(text || "{}");
  } catch {
    throw new Error(`${label} 不是合法 JSON`);
  }
}

function parseStringList(text: string): string[] {
  return String(text || "")
    .split("\n")
    .map((line) => line.trim())
    .filter(Boolean);
}

function parseAssignmentMap(text: string, parseValue: boolean): JsonObject {
  const result: JsonObject = {};
  for (const [index, line] of String(text || "").split("\n").entries()) {
    const trimmed = line.trim();
    if (!trimmed) continue;
    const separator = trimmed.indexOf("=");
    if (separator === -1) throw new Error(`第 ${index + 1} 行缺少 =`);
    const key = trimmed.slice(0, separator).trim();
    const rawValue = trimmed.slice(separator + 1).trim();
    result[key] = parseValue ? parseLooseValue(rawValue) : rawValue;
  }
  return result;
}

function parseLooseValue(value: string): unknown {
  try {
    return JSON.parse(value);
  } catch {
    return value;
  }
}

function formatAssignmentMap(value: unknown): string {
  return Object.entries(isPlainObject(value) ? value : {})
    .map(([key, item]) => `${key}=${typeof item === "string" ? item : JSON.stringify(item)}`)
    .join("\n");
}

function formatStringList(value: unknown): string {
  return Array.isArray(value) ? value.join("\n") : "";
}

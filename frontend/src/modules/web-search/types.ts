/** Web Search 处理模式（与后端读取字段一致）。 */
export type WebSearchMode = "simulate" | "convert" | "disabled";

/** 服务端返回的单个 Web Search Key（字段可能缺失，规范化由 state 层负责）。 */
export interface WebSearchKeyDto {
  id?: string | null;
  position?: number | null;
  client_id?: string | null;
  provider?: string | null;
  key?: string | null;
  api_key?: string | null;
  enabled?: boolean | null;
  usage_count?: number | null;
  usage_limit?: number | null;
  key_usage_limit?: number | null;
}

/** 服务端返回的 Web Search 配置（宽松结构，进入页面后必须经 state 层规范化）。 */
export interface WebSearchConfigDto {
  mode?: unknown;
  strict?: unknown;
  providers?: unknown;
  default_key_usage_limit?: unknown;
  key_usage_limit?: unknown;
  keys?: unknown;
}

/** 页面使用的 Key 视图模型：既用于已提交配置，也用于抽屉草稿。 */
export interface WebSearchKeyView {
  client_id: string;
  id: string | null;
  provider: string;
  key: string;
  enabled: boolean;
  usage_count: number;
  usage_limit: number;
  key_usage_limit: number;
}

/** 页面使用的已提交配置视图模型（唯一事实来源：服务端响应）。 */
export interface WebSearchConfigView {
  mode: WebSearchMode;
  strict: boolean;
  providers: string[];
  default_key_usage_limit: number;
  keys: WebSearchKeyView[];
}

/** Key 抽屉草稿（与视图模型同构，便于整行替换）。 */
export type WebSearchKeyDraft = WebSearchKeyView;

/** 保存配置时提交的单个 Key。 */
export interface WebSearchSaveKeyPayload {
  id?: string;
  provider: string;
  key: string;
  enabled: boolean;
  usage_count: number;
  usage_limit: number;
}

/** 保存配置提交载荷。 */
export interface WebSearchSavePayload {
  mode: WebSearchMode;
  strict: boolean;
  keys: WebSearchSaveKeyPayload[];
}

/** 导入提交载荷：keys 保留导入文件原始结构，由后端按 (provider, key) 合并。 */
export interface WebSearchImportPayload {
  mode: WebSearchMode;
  strict: boolean;
  key_usage_limit: number;
  keys: unknown[];
}

/** 导出文件中的单个 Key。 */
export interface WebSearchExportKey {
  provider: string;
  key: string;
  enabled: boolean;
  usage_count: number;
  usage_limit: number;
}

/** 导出文件结构。 */
export interface WebSearchExportPayload {
  exported_at: string;
  type: "web_search";
  mode: WebSearchMode;
  strict: boolean;
  key_usage_limit: number;
  keys: WebSearchExportKey[];
}

/** test-key 接口响应（信封已由 HTTP 客户端解包）。 */
export interface WebSearchTestKeyResponsePayload {
  ok?: boolean | null;
  duration_ms?: number | null;
  key?: WebSearchKeyDto | null;
  result?: unknown;
  config?: WebSearchConfigDto | null;
  error?: string | null;
}

/** 页面展示的测试结果视图模型。 */
export interface WebSearchTestResultView {
  ok: boolean;
  duration_ms?: number | null;
  key?: WebSearchKeyView | null;
  result?: unknown;
  error?: string;
}

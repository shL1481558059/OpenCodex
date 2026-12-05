import { request } from "@/shared/http/client";
import type {
  WebSearchConfigDto,
  WebSearchImportPayload,
  WebSearchSavePayload,
  WebSearchTestKeyResponsePayload,
} from "../types";

/** 读取 Web Search 配置。 */
export function getWebSearchConfig(signal?: AbortSignal): Promise<WebSearchConfigDto> {
  return request<WebSearchConfigDto>("/web-search", { signal });
}

/** 保存 Web Search 配置（整份替换 mode/strict/keys）。 */
export function saveWebSearchConfig(
  payload: WebSearchSavePayload,
  signal?: AbortSignal,
): Promise<WebSearchConfigDto> {
  return request<WebSearchConfigDto>("/web-search", { method: "POST", body: payload, signal });
}

/** 合并导入 Web Search 配置（后端按 provider + key 去重）。 */
export function importWebSearchConfig(
  payload: WebSearchImportPayload,
  signal?: AbortSignal,
): Promise<WebSearchConfigDto> {
  return request<WebSearchConfigDto>("/web-search/import", { method: "POST", body: payload, signal });
}

/** 测试单个已保存的 Web Search Key。 */
export function testWebSearchKey(
  id: string,
  signal?: AbortSignal,
): Promise<WebSearchTestKeyResponsePayload> {
  return request<WebSearchTestKeyResponsePayload>("/web-search/test-key", {
    method: "POST",
    body: { id },
    signal,
  });
}

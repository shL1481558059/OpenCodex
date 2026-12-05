import { request } from "@/shared/http/client";
import type { LogDetailResponse } from "../types";

/**
 * 读取错误请求详情。
 *
 * 后端该端点属于日志域（`GET /logs/{id}`）；仪表盘只消费其中少量只读字段，
 * 因此在这里保留一个窄接口，避免 dashboard 反向依赖 logs 模块内部实现。
 * 待 logs 模块发布公开入口（`modules/logs/index.ts`）并在 ARCHITECTURE.md 登记后，
 * 可改为从 logs 模块导入同一个函数。
 */
export function getErrorLogDetail(logId: string, signal?: AbortSignal): Promise<LogDetailResponse> {
  return request<LogDetailResponse>(`/logs/${encodeURIComponent(logId)}`, { signal });
}

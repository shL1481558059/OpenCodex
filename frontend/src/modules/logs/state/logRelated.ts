/**
 * 「关联日志」跳转的筛选构造：主请求 <-> OCR/渠道尝试子日志互查。
 *
 * 从主请求查看子日志时使用主请求的数据库 id 作为 parent_request_log_id（后端按
 * ParentRequestLogId 匹配）；从子日志回到主请求时用 request_id 找主请求。
 * 时间范围沿用当前已应用范围，其它筛选全部重置——这是历史行为。
 */

import { cloneLogFilters, createDefaultLogFilters, type LogFilterState, type LogQuickIdentifierField } from "./logFilters";

export interface RelatedLogFilters {
  filters: LogFilterState;
  identifierField: LogQuickIdentifierField;
}

export function buildRelatedLogFilters(
  current: LogFilterState,
  parentLogId: string | number | null | undefined,
  requestId: string,
  requestType: string
): RelatedLogFilters {
  const isChildQuery = requestType === "attempt" || requestType === "ocr";
  const next = createDefaultLogFilters();
  next.created_from = current.created_from ? new Date(current.created_from.getTime()) : next.created_from;
  next.created_to = current.created_to ? new Date(current.created_to.getTime()) : next.created_to;

  if (isChildQuery && parentLogId !== null && parentLogId !== undefined && parentLogId !== "") {
    next.parent_request_log_id = String(parentLogId);
    next.request_id = "";
  } else {
    next.request_id = requestId || "";
  }
  next.request_type = requestType || "";

  return {
    filters: cloneLogFilters(next),
    identifierField: isChildQuery && parentLogId ? "parent_request_log_id" : "request_id"
  };
}

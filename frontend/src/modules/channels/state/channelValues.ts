import type { Channel, ChannelModelMapping, JsonObject } from "../api/channels";

/** 渠道表单里「分组」字段的标准化文案。 */
export function normalizeGroupNameText(value: unknown): string {
  return String(value || "").trim();
}

/** Base URL 的标准化文案。 */
export function normalizeBaseUrlText(value: unknown): string {
  return String(value || "").trim();
}

/** 优先级必须是 >= 0 的整数，非法值回落到 0。 */
export function normalizePriorityValue(value: unknown): number {
  const priority = Number(value ?? 0);
  return Number.isInteger(priority) && priority >= 0 ? priority : 0;
}

/** 容量必须是正整数；空值表示不限。 */
export function normalizeCapacityValue(value: unknown): number | null {
  if (value === null || value === undefined || value === "") {
    return null;
  }

  const capacity = Number(value);
  return Number.isInteger(capacity) && capacity > 0 ? capacity : null;
}

/** 归一化渠道模型映射，过滤空模型并补全上游模型。 */
export function normalizeModels(models: unknown): ChannelModelMapping[] {
  if (!Array.isArray(models)) return [];
  return models
    .map((item) => {
      const source = (item || {}) as { model?: unknown; upstream_model?: unknown };
      const model = String(source.model || "").trim();
      return {
        model,
        upstream_model: String(source.upstream_model || model).trim() || model
      };
    })
    .filter((item) => item.model);
}

/** 单条模型映射的默认值。 */
export function defaultModelMapping(model = ""): ChannelModelMapping {
  const normalized = String(model || "").trim();
  return {
    model: normalized,
    upstream_model: normalized
  };
}

/** 判断是否为普通对象（非数组）。 */
export function isPlainObject(value: unknown): value is JsonObject {
  return Boolean(value) && typeof value === "object" && !Array.isArray(value);
}

/** 去重并修剪空白后的字符串列表。 */
export function uniqueStringList(values: unknown): string[] {
  const seen = new Set<string>();
  const result: string[] = [];
  for (const value of Array.isArray(values) ? values : []) {
    const text = String(value || "").trim();
    if (text && !seen.has(text)) {
      seen.add(text);
      result.push(text);
    }
  }
  return result;
}

/** 按关键字过滤候选项，供 el-autocomplete 使用。 */
export function buildSuggestions(values: unknown, query: unknown): { value: string }[] {
  const lowered = String(query || "").toLowerCase();
  return (Array.isArray(values) ? values : [])
    .filter((value) => String(value).toLowerCase().includes(lowered))
    .map((value) => ({ value: String(value) }));
}

/** 格式化 JSON 文案（导入抽屉、请求头展示）。 */
export function formatJson(value: unknown): string {
  return JSON.stringify(value, null, 2) ?? "";
}

/** 毫秒展示。 */
export function displayMs(value: unknown): string {
  return value === null || value === undefined ? "-" : `${value} ms`;
}

/** 渠道容量状态（当前并发 / 上限）。 */
export function formatCapacityStatus(channel: Channel | null | undefined): string {
  const activeRequests = Number(channel?.active_requests ?? 0);
  const capacity = normalizeCapacityValue(channel?.capacity);
  return `${activeRequests} / ${capacity ?? "-"}`;
}

/** 健康状态文案。 */
export function formatHealthStatus(value: unknown): string {
  switch (value) {
    case "disabled":
      return "停用";
    case "open":
      return "熔断开启";
    case "half_open":
      return "降级";
    default:
      return "健康";
  }
}

/** 健康状态标签类型。 */
export function healthStatusTagType(value: unknown): "success" | "warning" | "danger" | "info" {
  switch (value) {
    case "disabled":
      return "info";
    case "open":
      return "danger";
    case "half_open":
      return "warning";
    default:
      return "success";
  }
}

/** 下一个渠道优先级（当前最大值 + 1）。 */
export function nextChannelPriority(channels: Channel[]): number {
  return channels.reduce((maxPriority, channel) => {
    const priority = normalizePriorityValue(channel?.priority);
    return Math.max(maxPriority, priority);
  }, -1) + 1;
}

/** 批量测试的最大输出 tokens（非法值回落 256）。 */
export function normalizeBulkMaxOutputTokens(value: unknown): number {
  const number = Number(value);
  return Number.isInteger(number) && number > 0 ? number : 256;
}

/** 批量测试并发数（1-10）。 */
export function normalizeBulkConcurrency(value: unknown): number {
  const number = Number(value);
  if (!Number.isInteger(number) || number <= 0) {
    return 3;
  }

  return Math.min(number, 10);
}

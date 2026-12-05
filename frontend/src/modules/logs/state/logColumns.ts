/**
 * 日志表格列定义与列顺序/可见性规则。
 *
 * 列设置只是页面 UI 状态，但「默认隐藏请求列」「恢复默认顺序」「上移下移边界」
 * 是明确规则，抽成纯函数便于测试，视图只绑定 ref。
 */

export interface LogColumnDefinition {
  key: string;
  prop?: string;
  label: string;
  width?: number;
  minWidth?: number;
  showOverflowTooltip?: boolean;
}

export const LOG_COLUMN_DEFINITIONS: readonly LogColumnDefinition[] = [
  { key: "created_at", prop: "created_at", label: "时间", width: 220 },
  { key: "request_id", prop: "request_id", label: "请求", width: 130, showOverflowTooltip: true },
  { key: "conversation_key", prop: "conversation_key", label: "会话", width: 180, showOverflowTooltip: true },
  { key: "request_status", prop: "request_status", label: "状态", width: 100 },
  { key: "owner_username", prop: "owner_username", label: "用户", width: 120, showOverflowTooltip: true },
  { key: "api_key_id", prop: "api_key_id", label: "Key 名称", width: 140, showOverflowTooltip: true },
  { key: "model", prop: "model", label: "模型", minWidth: 260 },
  { key: "channel_id", prop: "channel_id", label: "渠道", minWidth: 130, showOverflowTooltip: true },
  { key: "status_code", prop: "status_code", label: "状态码", width: 90 },
  { key: "latency", label: "耗时 / TTFT", width: 150 },
  { key: "tokens", label: "Token", width: 210 },
  { key: "tps", label: "输出速度", width: 130 },
  { key: "cost", prop: "cost", label: "成本", width: 150 }
];

export const LOG_COLUMN_KEYS: readonly string[] = LOG_COLUMN_DEFINITIONS.map((column) => column.key);

/** 默认不显示请求 ID 列（默认可见列 = 全部列 - request_id）。 */
export const DEFAULT_LOG_COLUMN_KEYS: readonly string[] = LOG_COLUMN_KEYS.filter((key) => key !== "request_id");

/**
 * 把某列移动一格。越界时原样返回新数组，保证模板里 disabled 之外的双保险。
 * direction 为负数上移、正数下移。
 */
export function moveColumnOrder(order: readonly string[], index: number, direction: number): string[] {
  const next = order.slice();
  const target = index + direction;
  if (index < 0 || index >= next.length) return next;
  if (target < 0 || target >= next.length) return next;
  const [item] = next.splice(index, 1);
  next.splice(target, 0, item);
  return next;
}

/** 按给定顺序返回列定义，未知 key 被忽略。 */
export function orderLogColumns(order: readonly string[]): LogColumnDefinition[] {
  const byKey = new Map(LOG_COLUMN_DEFINITIONS.map((column) => [column.key, column]));
  return order.map((key) => byKey.get(key)).filter((column): column is LogColumnDefinition => Boolean(column));
}

/** 只保留可见列。 */
export function visibleLogColumns(
  order: readonly string[],
  visibleKeys: readonly string[]
): LogColumnDefinition[] {
  return orderLogColumns(order).filter((column) => visibleKeys.includes(column.key));
}

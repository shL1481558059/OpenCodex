/** 渠道列设置只管理展示，不影响渠道数据、权限或分组排序。 */
export interface ChannelColumnDefinition {
  key: string;
  label: string;
  superadminOnly?: boolean;
}

export const CHANNEL_COLUMNS_STORAGE_KEY = "opencodex-channel-columns";

export const CHANNEL_COLUMN_DEFINITIONS: readonly ChannelColumnDefinition[] = [
  { key: "owner_username", label: "所属用户", superadminOnly: true },
  { key: "group_name", label: "分组" },
  { key: "name", label: "名称" },
  { key: "type", label: "服务类型" },
  { key: "baseurl", label: "Base URL" },
  { key: "priority", label: "优先级" },
  { key: "capacity", label: "容量状态" },
  { key: "health_status", label: "健康状态" },
  { key: "enabled", label: "状态开关" },
];

export const DEFAULT_CHANNEL_COLUMN_KEYS: readonly string[] =
  CHANNEL_COLUMN_DEFINITIONS.map(column => column.key);

/** 窄桌面暂时隐藏所属用户列，不改写用户保存的列选择。 */
export function isChannelColumnVisible(
  key: string,
  visibleKeys: readonly string[],
  isSmallDesktop: boolean,
): boolean {
  if (!visibleKeys.includes(key)) return false;
  if (key === "owner_username" && isSmallDesktop) return false;
  return true;
}

import type { Channel, ChannelRuntimeListResponse, ChannelRuntimeSnapshot } from "../api/channels";

/**
 * 把 SSE 运行时快照合并进渠道列表。
 *
 * 只覆盖运行时字段（并发、健康状态、容量、启停），不改动列表顺序与其它配置；
 * 快照为空时返回原列表（与迁移前行为一致），避免无意义的重新渲染。
 */
export function applyChannelRuntimePayload(
  channels: Channel[],
  payload: ChannelRuntimeListResponse | unknown
): Channel[] {
  const source = (payload || {}) as { channels?: unknown };
  const list = Array.isArray(source.channels) ? (source.channels as ChannelRuntimeSnapshot[]) : [];
  const runtimeMap = new Map<string, ChannelRuntimeSnapshot>();
  for (const item of list) {
    if (item?.id) runtimeMap.set(String(item.id), item);
  }
  if (runtimeMap.size === 0) return channels;

  return channels.map((channel) => {
    const runtime = runtimeMap.get(String(channel.id));
    if (!runtime) return channel;
    return {
      ...channel,
      active_requests: runtime.active_requests ?? channel.active_requests ?? 0,
      health_status: runtime.health_status ?? channel.health_status,
      capacity: runtime.capacity ?? channel.capacity,
      enabled: runtime.enabled ?? channel.enabled
    };
  });
}

export interface ChannelScopedModelInput {
  model?: string | null;
  channel_id?: string | null;
  channel_name?: string | null;
}

function normalizeChannelId(value: string): string {
  return value.replaceAll("-", "").toLowerCase();
}

/** 将代理内部的渠道作用域模型标识还原为可读模型名称。 */
export function formatChannelScopedModel(
  row: ChannelScopedModelInput | null | undefined,
): string {
  const model = String(row?.model || "").trim();
  const match = /^ocxp-channel-([^/]+)\/(.+)$/.exec(model);
  if (!match) return model;

  const channelId = String(row?.channel_id || "").trim();
  if (
    channelId
    && normalizeChannelId(match[1]) !== normalizeChannelId(channelId)
  ) {
    return model;
  }

  const channelName = String(row?.channel_name || "").trim();
  return channelName ? `${channelName}/${match[2]}` : match[2];
}

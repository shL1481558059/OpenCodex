import type { JsonObject } from "../api/channels";

/** 导出文件的结构。 */
export interface ChannelExportPayload {
  exported_at: string;
  type: "channels";
  channels: unknown[];
}

/** 生成渠道导出 payload。 */
export function buildChannelExportPayload(
  channels: unknown[],
  exportedAt: string = new Date().toISOString()
): ChannelExportPayload {
  return {
    exported_at: exportedAt,
    type: "channels",
    channels: Array.isArray(channels) ? channels : []
  };
}

/** 导入解析成功结果。 */
export interface ChannelImportSuccess {
  ok: true;
  channels: unknown[];
}

/** 导入解析失败结果（message 直接用于界面提示）。 */
export interface ChannelImportFailure {
  ok: false;
  message: string;
}

export type ChannelImportParseResult = ChannelImportSuccess | ChannelImportFailure;

/**
 * 解析渠道导入文件。
 *
 * 只做解析与字段校验，不改动已提交的渠道列表：解析失败时调用方直接提示，
 * 校验通过后再由调用方发起正式导入请求。
 */
export function parseChannelImportContent(text: string): ChannelImportParseResult {
  let parsed: unknown;
  try {
    parsed = JSON.parse(text);
  } catch (error) {
    return { ok: false, message: error instanceof Error ? error.message : String(error) };
  }

  const record = (parsed || {}) as { channels?: unknown };
  const channels = Array.isArray(record.channels)
    ? record.channels
    : Array.isArray(parsed)
      ? (parsed as unknown[])
      : null;
  if (!channels) {
    return { ok: false, message: "导入文件格式不正确：缺少 channels 数组" };
  }

  for (let i = 0; i < channels.length; i += 1) {
    const channel = (channels[i] || {}) as JsonObject;
    const name = String(channel.name || "").trim();
    const baseurl = String(channel.baseurl || "").trim();
    const id = String(channel.id || "").trim();
    if (!id || !name || !baseurl) {
      return {
        ok: false,
        message: `导入文件第 ${i + 1} 个渠道缺少必填字段（id / name / baseurl）`
      };
    }
    if (!/^https?:\/\//i.test(baseurl)) {
      return {
        ok: false,
        message: `导入文件第 ${i + 1} 个渠道的 baseurl 必须以 http:// 或 https:// 开头`
      };
    }
  }

  return { ok: true, channels };
}

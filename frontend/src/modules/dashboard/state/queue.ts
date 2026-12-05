import type { ActiveChannelQueueModel } from "../types";

/**
 * 请求队列数据归一化。
 *
 * SSE 载荷是不可信 JSON，这里统一做类型收敛/过滤；过滤规则与旧页面一致：
 * 渠道必须有 id/name 且处理中数量 > 0，模型对必须处理中数量 > 0。
 */

export const QUEUE_VISIBLE_MODEL_LIMIT = 2;
export const QUEUE_VISIBLE_CHANNEL_LIMIT = 3;

export interface QueueChannel {
  channel_id: string;
  channel_name: string;
  processing_count: number;
  models: ActiveChannelQueueModel[];
}

function normalizeQueueModels(models: unknown): ActiveChannelQueueModel[] {
  const list = Array.isArray(models) ? models : [];
  return list
    .map((item: unknown) => {
      const record = (item ?? {}) as Record<string, unknown>;
      return {
        model: String(record.model || "").trim(),
        upstream_model: String(record.upstream_model || "").trim(),
        processing_count: Number(record.processing_count || 0),
      };
    })
    .filter((item) => item.processing_count > 0);
}

/** 归一化 `queue` SSE 事件/接口载荷。 */
export function normalizeQueuePayload(payload: unknown): QueueChannel[] {
  const record = (payload ?? {}) as Record<string, unknown>;
  const channels = Array.isArray(record.channels) ? record.channels : [];
  return channels
    .map((item: unknown) => {
      const entry = (item ?? {}) as Record<string, unknown>;
      return {
        channel_id: String(entry.channel_id || "").trim(),
        channel_name: String(entry.channel_name || "").trim(),
        processing_count: Number(entry.processing_count || 0),
        models: normalizeQueueModels(entry.models),
      };
    })
    .filter((item) => item.channel_id.length > 0 && item.channel_name.length > 0 && item.processing_count > 0);
}

/** 拆分首屏展示项与「查看更多」溢出项。 */
export function splitQueueChannels(
  channels: QueueChannel[],
  limit: number = QUEUE_VISIBLE_CHANNEL_LIMIT,
): { top: QueueChannel[]; overflow: QueueChannel[] } {
  return { top: channels.slice(0, limit), overflow: channels.slice(limit) };
}

export function visibleQueueModels(item: QueueChannel | null | undefined): ActiveChannelQueueModel[] {
  return Array.isArray(item?.models) ? item.models.slice(0, QUEUE_VISIBLE_MODEL_LIMIT) : [];
}

export function hiddenQueueModels(item: QueueChannel | null | undefined): ActiveChannelQueueModel[] {
  return Array.isArray(item?.models) ? item.models.slice(QUEUE_VISIBLE_MODEL_LIMIT) : [];
}

export function queueModelOverflowCount(item: QueueChannel | null | undefined): number {
  return Math.max(0, (Array.isArray(item?.models) ? item.models.length : 0) - QUEUE_VISIBLE_MODEL_LIMIT);
}

export function queueModelKey(model: ActiveChannelQueueModel | null | undefined): string {
  return `${model?.model || "-"}\n${model?.upstream_model || "-"}`;
}

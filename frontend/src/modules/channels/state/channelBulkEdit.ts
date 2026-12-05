import {
  normalizeCapacityValue,
  normalizeGroupNameText,
  normalizePriorityValue
} from "./channelValues";
import type { Channel, JsonObject } from "../api/channels";

/** 批量编辑可修改字段的勾选状态。 */
export interface BulkEditFields {
  group_name: boolean;
  enabled: boolean;
  priority: boolean;
  capacity: boolean;
  timeout_seconds: boolean;
  retry_count: boolean;
  circuit_break_duration_seconds: boolean;
}

/** 批量编辑字段草稿。 */
export interface BulkEditDraft {
  group_name: string;
  enabled: boolean;
  priority: number;
  capacity: number;
  timeout_seconds: number;
  retry_count: number;
  circuit_break_duration_seconds: number;
}

/** 默认（全部未勾选）的批量编辑字段状态。 */
export function createBulkEditFields(): BulkEditFields {
  return {
    group_name: false,
    enabled: false,
    priority: false,
    capacity: false,
    timeout_seconds: false,
    retry_count: false,
    circuit_break_duration_seconds: false
  };
}

/** 批量编辑弹窗是否已有用户输入（勾选任意字段即视为存在未保存草稿）。 */
export function isBulkEditDirty(fields: BulkEditFields): boolean {
  return Object.values(fields).some((value) => value === true);
}

/** 默认批量编辑草稿。 */
export function createBulkEditDraft(): BulkEditDraft {
  return {
    group_name: "",
    enabled: true,
    priority: 0,
    capacity: 3,
    timeout_seconds: 120,
    retry_count: 3,
    circuit_break_duration_seconds: 0
  };
}

/** 用所选渠道的公共值预填批量编辑草稿；不一致的字段回落到默认值。 */
export function buildBulkEditDraft(selectedChannels: Channel[]): BulkEditDraft {
  const rows = Array.isArray(selectedChannels) ? selectedChannels : [];
  const commonSelectedValue = <T>(readValue: (channel: Channel) => T, fallback: T): T => {
    if (rows.length === 0) {
      return fallback;
    }
    const first = readValue(rows[0]);
    return rows.every((row) => Object.is(readValue(row), first)) ? first : fallback;
  };

  return {
    group_name: commonSelectedValue((channel) => normalizeGroupNameText(channel.group_name), ""),
    enabled: commonSelectedValue((channel) => channel.enabled !== false, true),
    priority: commonSelectedValue((channel) => normalizePriorityValue(channel.priority), 0),
    capacity: commonSelectedValue(
      (channel) => normalizeCapacityValue(channel.capacity) || 3,
      3
    ),
    timeout_seconds: commonSelectedValue((channel) => Number(channel.timeout_seconds || 120), 120),
    retry_count: commonSelectedValue((channel) => Number(channel.retry_count ?? 3), 3),
    circuit_break_duration_seconds: commonSelectedValue(
      (channel) => Number(channel.circuit_break_duration_seconds ?? 0),
      0
    )
  };
}

/** 按勾选字段构建 PATCH /channels/batch 的 patch；未勾选任何字段时抛错。 */
export function buildBulkChannelPatch(fields: BulkEditFields, draft: BulkEditDraft): JsonObject {
  const patch: JsonObject = {};
  if (fields.group_name) {
    patch.group_name = normalizeGroupNameText(draft.group_name);
  }
  if (fields.enabled) {
    patch.enabled = draft.enabled === true;
  }
  addBulkIntegerPatch(patch, fields.priority, "priority", draft.priority, "优先级", 0);
  addBulkIntegerPatch(patch, fields.capacity, "capacity", draft.capacity, "容量", 1);
  addBulkIntegerPatch(patch, fields.timeout_seconds, "timeout_seconds", draft.timeout_seconds, "超时秒数", 1);
  addBulkIntegerPatch(patch, fields.retry_count, "retry_count", draft.retry_count, "重试次数", 0);
  addBulkIntegerPatch(
    patch,
    fields.circuit_break_duration_seconds,
    "circuit_break_duration_seconds",
    draft.circuit_break_duration_seconds,
    "熔断时间",
    0
  );

  if (Object.keys(patch).length === 0) {
    throw new Error("请选择要修改的字段");
  }

  return patch;
}

function addBulkIntegerPatch(
  patch: JsonObject,
  enabled: boolean,
  key: string,
  value: unknown,
  label: string,
  min: number
): void {
  if (!enabled) {
    return;
  }

  const number = Number(value);
  if (!Number.isInteger(number) || number < min) {
    throw new Error(`${label}必须是大于等于 ${min} 的整数`);
  }

  patch[key] = number;
}

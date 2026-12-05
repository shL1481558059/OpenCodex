import { normalizeBaseUrlText, normalizeGroupNameText, normalizeModels, uniqueStringList } from "./channelValues";
import type { Channel } from "../api/channels";

/** 同一分组内按 Base URL 聚合的渠道块。 */
export interface ChannelBaseUrlGroup {
  key: string;
  baseurl: string;
  channels: Channel[];
  types: string[];
  keyVariants: number;
  modelCount: number;
  enabledCount: number;
}

/** 渠道分组区块（按 group_name 聚合，未分组排最后）。 */
export interface ChannelGroupedSection {
  key: string;
  label: string;
  baseUrlGroups: ChannelBaseUrlGroup[];
  channelCount: number;
  enabledCount: number;
}

/**
 * 把渠道列表聚合成「分组 -> Base URL -> 渠道」结构。
 *
 * 纯展示转换：不修改入参，未分组固定排最后，组内按渠道数量降序、Base URL 升序。
 */
export function buildGroupedChannelSections(
  sourceChannels: Channel[] | null | undefined
): ChannelGroupedSection[] {
  const sections = new Map<
    string,
    { key: string; label: string; baseMap: Map<string, { key: string; baseurl: string; channels: Channel[] }> }
  >();
  for (const channel of sourceChannels || []) {
    const groupName = normalizeGroupNameText(channel.group_name);
    const groupKey = groupName || "__ungrouped";
    const baseurl = normalizeBaseUrlText(channel.baseurl);
    const baseKey = baseurl || "__empty_baseurl";

    if (!sections.has(groupKey)) {
      sections.set(groupKey, {
        key: groupKey,
        label: groupName || "未分组",
        baseMap: new Map()
      });
    }

    const section = sections.get(groupKey);
    if (!section) continue;
    if (!section.baseMap.has(baseKey)) {
      section.baseMap.set(baseKey, {
        key: `${groupKey}:${baseKey}`,
        baseurl,
        channels: []
      });
    }

    section.baseMap.get(baseKey)?.channels.push(channel);
  }

  return Array.from(sections.values())
    .map((section) => {
      const baseUrlGroups = Array.from(section.baseMap.values())
        .map((group) => {
          const groupChannels = [...group.channels];
          return {
            ...group,
            channels: groupChannels,
            types: uniqueStringList(groupChannels.map((channel) => channel.type)).sort(compareChannelType),
            keyVariants: countDistinctNonEmpty(groupChannels.map((channel) => channel.apikey)),
            modelCount: groupChannels.reduce(
              (sum, channel) => sum + normalizeModels(channel.models).length,
              0
            ),
            enabledCount: groupChannels.filter((channel) => channel.enabled !== false).length
          };
        })
        .sort(
          (left, right) =>
            right.channels.length - left.channels.length
            || left.baseurl.localeCompare(right.baseurl)
        );

      const channelCount = baseUrlGroups.reduce((sum, group) => sum + group.channels.length, 0);
      const enabledCount = baseUrlGroups.reduce((sum, group) => sum + group.enabledCount, 0);
      return {
        key: section.key,
        label: section.label,
        baseUrlGroups,
        channelCount,
        enabledCount
      };
    })
    .sort(compareGroupedSections);
}

/** 分组排序：未分组永远排最后，其余按名称。 */
export function compareGroupedSections(left: ChannelGroupedSection, right: ChannelGroupedSection): number {
  if (left.key === "__ungrouped" && right.key !== "__ungrouped") return 1;
  if (right.key === "__ungrouped" && left.key !== "__ungrouped") return -1;
  return left.label.localeCompare(right.label);
}

/** 渠道类型排序：responses -> messages -> chat -> 其它。 */
export function compareChannelType(left: string, right: string): number {
  const order: Record<string, number> = { responses: 0, messages: 1, chat: 2 };
  return (order[left] ?? 99) - (order[right] ?? 99) || String(left).localeCompare(String(right));
}

/** 统计去重后的非空文本数量。 */
export function countDistinctNonEmpty(values: unknown[]): number {
  const items = new Set<string>();
  for (const value of values || []) {
    const text = String(value || "").trim();
    if (text) {
      items.add(text);
    }
  }
  return items.size;
}

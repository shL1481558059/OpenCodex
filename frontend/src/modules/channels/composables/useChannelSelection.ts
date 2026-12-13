import { computed, ref, type Ref } from "vue";
import type { CheckboxValueType } from "element-plus";
import type { Channel } from "../api/channels";

export function useChannelSelection(channels: Ref<Channel[]>) {
  const selectedChannels = ref<Channel[]>([]);
  const selectedChannelIds = computed(() => new Set(selectedChannels.value.map(channel => channel.id)));
  const allMobileChannelsSelected = computed(() =>
    channels.value.length > 0 && channels.value.every(channel => selectedChannelIds.value.has(channel.id))
  );
  const someMobileChannelsSelected = computed(() =>
    selectedChannels.value.length > 0 && !allMobileChannelsSelected.value
  );

  function handleChannelSelectionChange(selection: unknown): void {
    selectedChannels.value = Array.isArray(selection) ? selection : [];
  }

  /** 数据替换后按原 ID 保留选择，引用同步到当前列表，删除的渠道自然移除。 */
  function reconcileSelectedChannels(): void {
    const selectedIds = new Set(selectedChannels.value.map(channel => channel.id));
    selectedChannels.value = channels.value.filter(channel => selectedIds.has(channel.id));
  }

  function isChannelSelected(channel: Channel | null | undefined): boolean {
    return selectedChannelIds.value.has(channel?.id as string);
  }

  function setMobileChannelSelection(channel: Channel | null | undefined, checked: CheckboxValueType): void {
    const channelId = channel?.id;
    if (!channelId) return;
    if (checked) {
      if (!selectedChannelIds.value.has(channelId)) {
        selectedChannels.value = [...selectedChannels.value, channel];
      }
      return;
    }
    selectedChannels.value = selectedChannels.value.filter(item => item.id !== channelId);
  }

  function toggleAllMobileChannels(checked: CheckboxValueType): void {
    selectedChannels.value = checked ? [...channels.value] : [];
  }

  /** 单组的选择变化只替换该组成员，保留其他组的已选渠道。 */
  function handleGroupedSelectionChange(groupRows: Channel[] | null | undefined, selection: unknown): void {
    const groupIds = new Set((groupRows || []).map(row => row.id));
    const selectedInGroup = Array.isArray(selection) ? selection : [];
    selectedChannels.value = [
      ...selectedChannels.value.filter(row => !groupIds.has(row.id)),
      ...selectedInGroup,
    ];
  }

  return {
    selectedChannels,
    selectedChannelIds,
    allMobileChannelsSelected,
    someMobileChannelsSelected,
    handleChannelSelectionChange,
    reconcileSelectedChannels,
    isChannelSelected,
    setMobileChannelSelection,
    toggleAllMobileChannels,
    handleGroupedSelectionChange,
  };
}

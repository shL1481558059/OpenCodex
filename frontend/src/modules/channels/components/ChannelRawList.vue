<template>
  <el-table
    v-if="!isMobile"
    ref="tableRef"
    v-loading="configLoading"
    :data="channels"
    row-key="id"
    class="channel-raw-table"
    empty-text="暂无渠道"
    @selection-change="emit('selection-change', $event)"
  >
    <el-table-column type="selection" width="48" />
    <el-table-column
      v-if="isSuperadmin && isColumnVisible('owner_username')"
      prop="owner_username"
      label="所属用户"
      min-width="130"
      show-overflow-tooltip
    />
    <el-table-column v-if="isColumnVisible('group_name')" prop="group_name" label="分组" width="105" show-overflow-tooltip>
      <template #default="{ row }">
        <el-tag v-if="normalizeGroupNameText(row.group_name)" effect="plain" type="info">
          {{ normalizeGroupNameText(row.group_name) }}
        </el-tag>
        <span v-else class="text-muted">未分组</span>
      </template>
    </el-table-column>
    <el-table-column v-if="isColumnVisible('name')" prop="name" label="名称" min-width="140" show-overflow-tooltip />
    <el-table-column v-if="isColumnVisible('type')" prop="type" label="服务类型" width="100">
      <template #default="{ row }">
        <el-tag>{{ row.type }}</el-tag>
      </template>
    </el-table-column>
    <el-table-column v-if="isColumnVisible('baseurl')" prop="baseurl" label="Base URL" min-width="180" show-overflow-tooltip />
    <el-table-column v-if="isColumnVisible('priority')" prop="priority" label="优先级" width="75" />
    <el-table-column v-if="isColumnVisible('capacity')" label="容量状态" width="105">
      <template #default="{ row }">{{ formatCapacityStatus(row) }}</template>
    </el-table-column>
    <el-table-column v-if="isColumnVisible('health_status')" label="健康状态" width="105">
      <template #default="{ row }">
        <el-tag :type="healthStatusTagType(row.health_status)">{{ formatHealthStatus(row.health_status) }}</el-tag>
      </template>
    </el-table-column>
    <el-table-column v-if="isColumnVisible('enabled')" label="状态" width="80" fixed="right">
      <template #default="{ row, $index }">
        <el-switch
          :model-value="row.enabled !== false"
          :loading="isChannelToggleSaving(row, $index)"
          :disabled="configLoading"
          :width="46"
          inline-prompt
          active-text="启用"
          inactive-text="停用"
          @change="emit('toggle-enabled', row, $index, $event)"
        />
      </template>
    </el-table-column>
    <el-table-column label="操作" width="150" min-width="150" align="center" fixed="right">
      <template #default="{ row, $index }">
        <div class="channel-action-buttons">
          <el-button size="small" :icon="Edit" class="action-btn" @click="emit('edit', row, $index)">
            编辑
          </el-button>
          <el-dropdown trigger="click">
            <el-button size="small" :icon="MoreFilled" class="action-btn">
              更多
            </el-button>
            <template #dropdown>
              <el-dropdown-menu>
                <el-dropdown-item :disabled="!canUseChatStreamTest(row)" @click="emit('test', row)">
                  <el-icon><Connection /></el-icon>测试连接
                  <span v-if="isImagesChannel(row)">（图片渠道不支持聊天流测试）</span>
                </el-dropdown-item>
                <el-dropdown-item @click="emit('pricing', row)">
                  <el-icon><Edit /></el-icon>模型信息
                </el-dropdown-item>
                <el-dropdown-item @click="emit('copy', row)">
                  <el-icon><DocumentCopy /></el-icon>复制
                </el-dropdown-item>
                <el-dropdown-item
                  :disabled="!canResetChannelHealth(row) || resetChannelHealthLoadingId === row.id"
                  @click="emit('reset-health', row)"
                >
                  <el-icon><Refresh /></el-icon>重置可用状态
                </el-dropdown-item>
                <el-dropdown-item divided @click="emit('delete', row)">
                  <el-icon><Delete /></el-icon>删除
                </el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>
        </div>
      </template>
    </el-table-column>
  </el-table>
  <div v-else v-loading="configLoading" class="mobile-channel-list">
    <div v-if="channels.length" class="mobile-selection-bar">
      <el-checkbox
        :model-value="allMobileChannelsSelected"
        :indeterminate="someMobileChannelsSelected"
        @change="emit('select-all', $event)"
      >
        全选
      </el-checkbox>
      <span>已选 {{ selectedCount }} 个</span>
    </div>
    <el-empty v-if="channels.length === 0" description="暂无渠道" />
    <article v-for="channel in channels" :key="channel.id" class="mobile-channel-card">
      <div class="mobile-channel-card__header">
        <el-checkbox
          :model-value="isChannelSelected(channel)"
          :aria-label="`选择渠道 ${channel.name || channel.id}`"
          @change="emit('select-channel', channel, $event)"
        />
        <div class="mobile-channel-card__identity">
          <strong>{{ channel.name || channel.id }}</strong>
          <span>{{ channel.id }}</span>
        </div>
        <el-switch
          :model-value="channel.enabled !== false"
          :loading="isChannelToggleSaving(channel, channelIndexById(channel.id))"
          :disabled="configLoading"
          :width="56"
          inline-prompt
          active-text="启用"
          inactive-text="停用"
          @change="emit('toggle-enabled', channel, channelIndexById(channel.id), $event)"
        />
      </div>

      <div class="mobile-channel-card__tags">
        <el-tag size="small">{{ channel.type }}</el-tag>
        <el-tag v-if="normalizeGroupNameText(channel.group_name)" size="small" effect="plain" type="info">
          {{ normalizeGroupNameText(channel.group_name) }}
        </el-tag>
        <el-tag size="small" :type="healthStatusTagType(channel.health_status)">
          {{ formatHealthStatus(channel.health_status) }}
        </el-tag>
      </div>

      <dl class="mobile-channel-card__details">
        <div v-if="isSuperadmin">
          <dt>所属用户</dt>
          <dd>{{ channel.owner_username || "-" }}</dd>
        </div>
        <div class="mobile-channel-card__url">
          <dt>Base URL</dt>
          <dd>{{ channel.baseurl || "未设置" }}</dd>
        </div>
        <div>
          <dt>优先级</dt>
          <dd>{{ channel.priority ?? 0 }}</dd>
        </div>
        <div>
          <dt>容量</dt>
          <dd>{{ formatCapacityStatus(channel) }}</dd>
        </div>
        <div>
          <dt>模型</dt>
          <dd>{{ normalizeModels(channel.models).length }}</dd>
        </div>
      </dl>

      <div class="mobile-channel-card__actions">
        <el-button :icon="Edit" @click="emit('edit', channel, channelIndexById(channel.id))">编辑</el-button>
        <el-button
          :icon="Connection"
          :disabled="!canUseChatStreamTest(channel)"
          @click="emit('test', channel)"
        >
          测试
        </el-button>
        <el-dropdown trigger="click">
          <el-button :icon="MoreFilled">更多</el-button>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item @click="emit('pricing', channel)">
                <el-icon><Edit /></el-icon>模型信息
              </el-dropdown-item>
              <el-dropdown-item @click="emit('copy', channel)">
                <el-icon><DocumentCopy /></el-icon>复制
              </el-dropdown-item>
              <el-dropdown-item
                :disabled="!canResetChannelHealth(channel) || resetChannelHealthLoadingId === channel.id"
                @click="emit('reset-health', channel)"
              >
                <el-icon><Refresh /></el-icon>重置可用状态
              </el-dropdown-item>
              <el-dropdown-item divided @click="emit('delete', channel)">
                <el-icon><Delete /></el-icon>删除
              </el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
      </div>
    </article>
  </div>
</template>

<script setup lang="ts">
import { ref } from "vue";
import type { TableInstance, CheckboxValueType } from "element-plus";
import { Connection, Delete, DocumentCopy, Edit, MoreFilled, Refresh } from "@element-plus/icons-vue";
import type { Channel } from "../api/channels";
import { canUseChatStreamTest, isImagesChannel } from "../state/channelImagesState.js";
import {
  formatCapacityStatus,
  formatHealthStatus,
  healthStatusTagType,
  normalizeGroupNameText,
  normalizeModels,
} from "../state/channelValues";

defineProps<{
  channels: Channel[];
  isMobile: boolean;
  configLoading: boolean;
  isSuperadmin: boolean;
  isColumnVisible: (key: string) => boolean;
  allMobileChannelsSelected: boolean;
  someMobileChannelsSelected: boolean;
  selectedCount: number;
  isChannelSelected: (channel: Channel) => boolean;
  channelIndexById: (id: string) => number;
  isChannelToggleSaving: (channel: Channel, index: number) => boolean;
  canResetChannelHealth: (channel: Channel) => boolean;
  resetChannelHealthLoadingId: string;
}>();

const emit = defineEmits<{
  "selection-change": [channels: Channel[]];
  "select-all": [checked: CheckboxValueType];
  "select-channel": [channel: Channel, checked: CheckboxValueType];
  "toggle-enabled": [channel: Channel, index: number, enabled: string | number | boolean];
  edit: [channel: Channel, index: number];
  test: [channel: Channel];
  pricing: [channel: Channel];
  copy: [channel: Channel];
  "reset-health": [channel: Channel];
  delete: [channel: Channel];
}>();

// 父页仍协调两种列表的选择；移动布局时保持原表格引用为空。
const tableRef = ref<TableInstance>();
defineExpose({ tableRef });
</script>

<style scoped>
.channel-raw-table {
  flex: 1;
  min-height: 0;
  width: 100%;
}

.mobile-channel-list {
  display: grid;
  gap: 10px;
  min-width: 0;
}

.mobile-selection-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 2px 2px 8px;
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

.mobile-channel-card {
  min-width: 0;
  padding: 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.mobile-channel-card__header {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.mobile-channel-card__identity {
  display: flex;
  flex: 1;
  min-width: 0;
  flex-direction: column;
  gap: 2px;
}

.mobile-channel-card__identity strong {
  min-width: 0;
  overflow-wrap: anywhere;
}

.mobile-channel-card__identity span {
  overflow: hidden;
  color: var(--el-text-color-secondary);
  font-size: 12px;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.mobile-channel-card__tags {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
  margin-top: 10px;
}

.mobile-channel-card__details {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px 16px;
  margin: 12px 0;
}

.mobile-channel-card__details > div {
  min-width: 0;
}

.mobile-channel-card__details dt {
  margin-bottom: 3px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.mobile-channel-card__details dd {
  min-width: 0;
  margin: 0;
  overflow-wrap: anywhere;
  font-size: 13px;
}

.mobile-channel-card__url {
  grid-column: 1 / -1;
}

.mobile-channel-card__actions {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 8px;
}

.mobile-channel-card__actions :deep(.el-button),
.mobile-channel-card__actions :deep(.el-dropdown) {
  width: 100%;
  margin: 0;
}

@media (max-width: 900px) {
  .channel-raw-table {
    flex: none;
    min-height: 0;
  }
}

@media (max-width: 767px) {

  .mobile-channel-card__header {
    align-items: flex-start;
  }

  .mobile-channel-card__header :deep(.el-switch) {
    flex-shrink: 0;
  }

  .mobile-channel-card__header > :deep(.el-checkbox) {
    min-width: 44px;
    min-height: 44px;
    margin-right: 0;
    justify-content: center;
  }

  .mobile-channel-card__actions :deep(.el-button) {
    padding-right: 8px;
    padding-left: 8px;
  }
}

@media (max-width: 360px) {
  .mobile-channel-card__actions {
    grid-template-columns: 1fr;
  }

  .mobile-channel-card__details {
    grid-template-columns: 1fr;
  }
}
</style>

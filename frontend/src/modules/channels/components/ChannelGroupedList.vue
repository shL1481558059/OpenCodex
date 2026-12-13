<template>
  <div v-loading="configLoading" class="channel-grouped-view">
    <div v-if="isMobile && channelCount" class="mobile-selection-bar">
      <el-checkbox
        :model-value="allMobileChannelsSelected"
        :indeterminate="someMobileChannelsSelected"
        @change="emit('select-all', $event)"
      >
        全选
      </el-checkbox>
      <span>已选 {{ selectedCount }} 个</span>
    </div>
    <el-empty v-if="groupedChannelSections.length === 0" description="暂无渠道" />
    <template v-else>
      <section
        v-for="section in groupedChannelSections"
        :key="section.key"
        class="channel-group-section"
      >
        <div class="channel-group-header">
          <div class="channel-group-title">
            <span>{{ section.label }}</span>
            <el-tag size="small" effect="plain">{{ section.channelCount }} 个渠道</el-tag>
            <el-tag size="small" type="success" effect="plain">启用 {{ section.enabledCount }}</el-tag>
          </div>
          <div class="channel-group-meta">{{ section.baseUrlGroups.length }} 个 Base URL</div>
        </div>

        <div
          v-for="baseGroup in section.baseUrlGroups"
          :key="baseGroup.key"
          class="base-url-section"
        >
          <div class="base-url-header">
            <div class="base-url-main">
              <strong :title="baseGroup.baseurl">{{ baseGroup.baseurl || "未设置 Base URL" }}</strong>
              <div class="base-url-types">
                <el-tag
                  v-for="type in baseGroup.types"
                  :key="type"
                  size="small"
                  effect="plain"
                >
                  {{ type }}
                </el-tag>
              </div>
            </div>
            <div class="base-url-stats">
              <span>{{ baseGroup.channels.length }} 渠道</span>
              <span>{{ baseGroup.keyVariants }} Key</span>
              <span>{{ baseGroup.modelCount }} 模型</span>
              <span>启用 {{ baseGroup.enabledCount }}</span>
            </div>
          </div>

          <el-table
            v-if="!isMobile"
            :data="baseGroup.channels"
            row-key="id"
            size="small"
            class="channel-group-table"
            empty-text="暂无渠道"
            @selection-change="emit('selection-change', baseGroup.channels, $event)"
          >
            <el-table-column type="selection" width="44" />
            <el-table-column prop="name" label="名称" min-width="150" show-overflow-tooltip />
            <el-table-column prop="type" label="服务类型" width="110">
              <template #default="{ row }">
                <el-tag size="small">{{ row.type }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column label="模型" width="80">
              <template #default="{ row }">{{ normalizeModels(row.models).length }}</template>
            </el-table-column>
            <el-table-column prop="priority" label="优先级" width="80" />
            <el-table-column label="容量" width="90">
              <template #default="{ row }">{{ formatCapacityStatus(row) }}</template>
            </el-table-column>
            <el-table-column label="健康" width="110">
              <template #default="{ row }">
                <el-tag size="small" :type="healthStatusTagType(row.health_status)">
                  {{ formatHealthStatus(row.health_status) }}
                </el-tag>
              </template>
            </el-table-column>
            <el-table-column label="状态" width="80" fixed="right">
              <template #default="{ row }">
                <el-switch
                  :model-value="row.enabled !== false"
                  :loading="isChannelToggleSaving(row, channelIndexById(row.id))"
                  :disabled="configLoading"
                  :width="46"
                  inline-prompt
                  active-text="启用"
                  inactive-text="停用"
                  @change="emit('toggle-enabled', row, channelIndexById(row.id), $event)"
                />
              </template>
            </el-table-column>
            <el-table-column label="操作" width="150" min-width="150" align="center" fixed="right">
              <template #default="{ row }">
                <div class="channel-action-buttons">
                  <el-button size="small" :icon="Edit" class="action-btn" @click="emit('edit', row, channelIndexById(row.id))">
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
          <div v-else class="mobile-channel-list mobile-channel-list--grouped">
            <article v-for="channel in baseGroup.channels" :key="channel.id" class="mobile-channel-card">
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
                <el-tag size="small" :type="healthStatusTagType(channel.health_status)">
                  {{ formatHealthStatus(channel.health_status) }}
                </el-tag>
              </div>
              <dl class="mobile-channel-card__details">
                <div class="mobile-channel-card__url">
                  <dt>Base URL</dt>
                  <dd>{{ channel.baseurl || "未设置" }}</dd>
                </div>
                <div>
                  <dt>模型</dt>
                  <dd>{{ normalizeModels(channel.models).length }}</dd>
                </div>
                <div>
                  <dt>优先级</dt>
                  <dd>{{ channel.priority ?? 0 }}</dd>
                </div>
                <div>
                  <dt>容量</dt>
                  <dd>{{ formatCapacityStatus(channel) }}</dd>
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
        </div>
      </section>
    </template>
  </div>
</template>

<script setup lang="ts">
import type { CheckboxValueType } from "element-plus";
import { Connection, Delete, DocumentCopy, Edit, MoreFilled, Refresh } from "@element-plus/icons-vue";
import type { Channel } from "../api/channels";
import type { ChannelGroupedSection } from "../state/channelGrouping";
import { canUseChatStreamTest, isImagesChannel } from "../state/channelImagesState.js";
import {
  formatCapacityStatus,
  formatHealthStatus,
  healthStatusTagType,
  normalizeModels,
} from "../state/channelValues";

defineProps<{
  groupedChannelSections: ChannelGroupedSection[];
  channelCount: number;
  isMobile: boolean;
  configLoading: boolean;
  allMobileChannelsSelected: boolean;
  someMobileChannelsSelected: boolean;
  selectedCount: number;
  isChannelSelected: (channel: Channel) => boolean;
  channelIndexById: (id: string) => number;
  isChannelToggleSaving: (channel: Channel, index: number) => boolean;
  canResetChannelHealth: (channel: Channel) => boolean;
  resetChannelHealthLoadingId: string;
}>();

// 分组只负责呈现，选择合并和业务命令继续使用父页的完整列表。
const emit = defineEmits<{
  "selection-change": [group: Channel[], selection: Channel[]];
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
</script>

<style scoped>
.channel-grouped-view {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 2px 2px 12px;
}

.channel-group-section + .channel-group-section {
  margin-top: 14px;
}

.channel-group-header,
.base-url-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.channel-group-header {
  min-height: 40px;
  padding: 0 2px 8px;
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.channel-group-title,
.base-url-types,
.base-url-stats {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.channel-group-title {
  min-width: 0;
  font-size: 15px;
  font-weight: 650;
}

.channel-group-meta,
.base-url-stats {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.base-url-section {
  padding: 10px 0 12px;
  border-bottom: 1px solid var(--el-border-color-extra-light);
}

.base-url-header {
  margin-bottom: 8px;
  padding: 0 2px;
}

.base-url-main {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.base-url-main strong {
  min-width: 0;
  max-width: min(680px, 58vw);
  overflow: hidden;
  color: var(--el-text-color-primary);
  font-size: 13px;
  font-weight: 650;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.channel-group-table {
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
  .channel-grouped-view {
    flex: none;
    min-height: 0;
  }

  .channel-grouped-view {
    overflow: visible;
  }

  .channel-group-header,
  .base-url-header,
  .base-url-main {
    align-items: flex-start;
    flex-direction: column;
  }

  .base-url-main strong {
    max-width: 100%;
  }
}

@media (max-width: 767px) {

  .channel-group-section + .channel-group-section {
    margin-top: 18px;
  }

  .channel-group-header {
    padding-bottom: 10px;
  }

  .base-url-section {
    padding: 12px 0 16px;
  }

  .base-url-main strong {
    white-space: normal;
    overflow-wrap: anywhere;
  }

  .mobile-channel-list--grouped {
    margin-top: 10px;
  }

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

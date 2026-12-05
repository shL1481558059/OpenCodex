<template>
  <div class="channels-page">
    <div class="toolbar">
      <div>
        <h2>渠道配置</h2>
        <div class="text-muted">保存单个渠道后立即生效</div>
      </div>
      <div class="toolbar-actions">
        <el-button :icon="Refresh" @click="loadChannels">刷新</el-button>
        <el-popover placement="bottom-end" :width="220" trigger="click">
          <template #reference>
            <el-button :icon="Setting">列设置</el-button>
          </template>
          <div class="log-column-settings">
            <div class="log-column-settings__header">
              <span>显示列</span>
              <el-button link type="primary" @click="resetChannelColumns">恢复默认</el-button>
            </div>
            <el-checkbox-group v-model="visibleChannelColumnKeys" class="log-column-settings__list">
              <div v-for="column in availableChannelColumns" :key="column.key" class="log-column-settings__item">
                <el-checkbox :label="column.key" :value="column.key">{{ column.label }}</el-checkbox>
              </div>
            </el-checkbox-group>
          </div>
        </el-popover>
        <el-tooltip :content="bulkChannelTestDisabledReason" :disabled="!bulkChannelTestDisabledReason">
          <span>
            <el-button :icon="Connection" :disabled="Boolean(bulkChannelTestDisabledReason)" @click="openBulkChannelTest">
              批量测试
            </el-button>
          </span>
        </el-tooltip>
        <el-button :icon="Edit" :disabled="selectedChannels.length === 0" @click="openBulkChannelEdit">
          批量编辑
        </el-button>
        <el-button :icon="Download" @click="exportChannels">导出</el-button>
        <el-button :icon="Upload" @click="triggerImportChannels">导入</el-button>
        <input
          ref="importChannelsInput"
          type="file"
          accept="application/json,.json"
          style="display:none"
          @change="handleImportChannelsFile"
        />
        <el-button type="primary" :icon="Plus" @click="openChannelDrawer()">新增渠道</el-button>
      </div>
    </div>

    <el-row :gutter="12" class="channel-stats">
      <el-col :span="12" :xs="24">
        <el-statistic title="渠道总数" :value="channels.length" />
      </el-col>
      <el-col :span="12" :xs="24">
        <el-statistic title="启用渠道" :value="enabledChannelCount" />
      </el-col>
    </el-row>

    <div class="table-area">
      <el-tabs v-model="channelView" class="channel-view-tabs" @tab-change="handleChannelViewChange">
        <el-tab-pane label="原始列表" name="raw">
          <el-table
            v-if="!isMobile"
            ref="channelTableRef"
            v-loading="configLoading"
            :data="channels"
            row-key="id"
            class="channel-raw-table"
            empty-text="暂无渠道"
            @selection-change="handleChannelSelectionChange"
          >
            <el-table-column type="selection" width="48" />
            <el-table-column
              v-if="session.isSuperadmin && isColumnVisible('owner_username')"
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
                  @change="toggleChannelEnabled(row, $index, $event)"
                />
              </template>
            </el-table-column>
            <el-table-column label="操作" width="150" min-width="150" align="center" fixed="right">
              <template #default="{ row, $index }">
                <div class="channel-action-buttons">
                  <el-button size="small" :icon="Edit" class="action-btn" @click="openChannelDrawer(row, $index)">
                    编辑
                  </el-button>
                  <el-dropdown trigger="click">
                    <el-button size="small" :icon="MoreFilled" class="action-btn">
                      更多
                    </el-button>
                    <template #dropdown>
                      <el-dropdown-menu>
                        <el-dropdown-item :disabled="!canUseChatStreamTest(row)" @click="openChannelTest(row)">
                          <el-icon><Connection /></el-icon>测试连接
                          <span v-if="isImagesChannel(row)">（图片渠道不支持聊天流测试）</span>
                        </el-dropdown-item>
                        <el-dropdown-item @click="openChannelPricing(row)">
                          <el-icon><Edit /></el-icon>模型信息
                        </el-dropdown-item>
                        <el-dropdown-item @click="copyChannel(row)">
                          <el-icon><DocumentCopy /></el-icon>复制
                        </el-dropdown-item>
                        <el-dropdown-item
                          :disabled="!canResetChannelHealth(row) || resetChannelHealthLoadingId === row.id"
                          @click="confirmResetChannelHealth(row)"
                        >
                          <el-icon><Refresh /></el-icon>重置可用状态
                        </el-dropdown-item>
                        <el-dropdown-item divided @click="confirmDeleteChannel(row)">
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
                @change="toggleAllMobileChannels"
              >
                全选
              </el-checkbox>
              <span>已选 {{ selectedChannels.length }} 个</span>
            </div>
            <el-empty v-if="channels.length === 0" description="暂无渠道" />
            <article v-for="channel in channels" :key="channel.id" class="mobile-channel-card">
              <div class="mobile-channel-card__header">
                <el-checkbox
                  :model-value="isChannelSelected(channel)"
                  :aria-label="`选择渠道 ${channel.name || channel.id}`"
                  @change="(checked) => setMobileChannelSelection(channel, checked)"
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
                  @change="toggleChannelEnabled(channel, channelIndexById(channel.id), $event)"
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
                <div v-if="session.isSuperadmin">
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
                <el-button :icon="Edit" @click="openChannelDrawer(channel, channelIndexById(channel.id))">编辑</el-button>
                <el-button
                  :icon="Connection"
                  :disabled="!canUseChatStreamTest(channel)"
                  @click="openChannelTest(channel)"
                >
                  测试
                </el-button>
                <el-dropdown trigger="click">
                  <el-button :icon="MoreFilled">更多</el-button>
                  <template #dropdown>
                    <el-dropdown-menu>
                      <el-dropdown-item @click="openChannelPricing(channel)">
                        <el-icon><Edit /></el-icon>模型信息
                      </el-dropdown-item>
                      <el-dropdown-item @click="copyChannel(channel)">
                        <el-icon><DocumentCopy /></el-icon>复制
                      </el-dropdown-item>
                      <el-dropdown-item
                        :disabled="!canResetChannelHealth(channel) || resetChannelHealthLoadingId === channel.id"
                        @click="confirmResetChannelHealth(channel)"
                      >
                        <el-icon><Refresh /></el-icon>重置可用状态
                      </el-dropdown-item>
                      <el-dropdown-item divided @click="confirmDeleteChannel(channel)">
                        <el-icon><Delete /></el-icon>删除
                      </el-dropdown-item>
                    </el-dropdown-menu>
                  </template>
                </el-dropdown>
              </div>
            </article>
          </div>
        </el-tab-pane>

        <el-tab-pane label="归并视图" name="grouped" lazy>
          <div v-loading="configLoading" class="channel-grouped-view">
            <div v-if="isMobile && channels.length" class="mobile-selection-bar">
              <el-checkbox
                :model-value="allMobileChannelsSelected"
                :indeterminate="someMobileChannelsSelected"
                @change="toggleAllMobileChannels"
              >
                全选
              </el-checkbox>
              <span>已选 {{ selectedChannels.length }} 个</span>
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
                    @selection-change="(selection) => handleGroupedSelectionChange(baseGroup.channels, selection)"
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
                          @change="toggleChannelEnabled(row, channelIndexById(row.id), $event)"
                        />
                      </template>
                    </el-table-column>
                    <el-table-column label="操作" width="150" min-width="150" align="center" fixed="right">
                      <template #default="{ row }">
                        <div class="channel-action-buttons">
                          <el-button size="small" :icon="Edit" class="action-btn" @click="openChannelDrawer(row, channelIndexById(row.id))">
                            编辑
                          </el-button>
                          <el-dropdown trigger="click">
                            <el-button size="small" :icon="MoreFilled" class="action-btn">
                              更多
                            </el-button>
                            <template #dropdown>
                              <el-dropdown-menu>
                                <el-dropdown-item :disabled="!canUseChatStreamTest(row)" @click="openChannelTest(row)">
                                  <el-icon><Connection /></el-icon>测试连接
                                  <span v-if="isImagesChannel(row)">（图片渠道不支持聊天流测试）</span>
                                </el-dropdown-item>
                                <el-dropdown-item @click="openChannelPricing(row)">
                                  <el-icon><Edit /></el-icon>模型信息
                                </el-dropdown-item>
                                <el-dropdown-item @click="copyChannel(row)">
                                  <el-icon><DocumentCopy /></el-icon>复制
                                </el-dropdown-item>
                                <el-dropdown-item
                                  :disabled="!canResetChannelHealth(row) || resetChannelHealthLoadingId === row.id"
                                  @click="confirmResetChannelHealth(row)"
                                >
                                  <el-icon><Refresh /></el-icon>重置可用状态
                                </el-dropdown-item>
                                <el-dropdown-item divided @click="confirmDeleteChannel(row)">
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
                          @change="(checked) => setMobileChannelSelection(channel, checked)"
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
                          @change="toggleChannelEnabled(channel, channelIndexById(channel.id), $event)"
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
                        <el-button :icon="Edit" @click="openChannelDrawer(channel, channelIndexById(channel.id))">编辑</el-button>
                        <el-button
                          :icon="Connection"
                          :disabled="!canUseChatStreamTest(channel)"
                          @click="openChannelTest(channel)"
                        >
                          测试
                        </el-button>
                        <el-dropdown trigger="click">
                          <el-button :icon="MoreFilled">更多</el-button>
                          <template #dropdown>
                            <el-dropdown-menu>
                              <el-dropdown-item @click="openChannelPricing(channel)">
                                <el-icon><Edit /></el-icon>模型信息
                              </el-dropdown-item>
                              <el-dropdown-item @click="copyChannel(channel)">
                                <el-icon><DocumentCopy /></el-icon>复制
                              </el-dropdown-item>
                              <el-dropdown-item
                                :disabled="!canResetChannelHealth(channel) || resetChannelHealthLoadingId === channel.id"
                                @click="confirmResetChannelHealth(channel)"
                              >
                                <el-icon><Refresh /></el-icon>重置可用状态
                              </el-dropdown-item>
                              <el-dropdown-item divided @click="confirmDeleteChannel(channel)">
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
        </el-tab-pane>
      </el-tabs>
    </div>

    <!-- 渠道编辑 Drawer -->
    <el-drawer
      v-model="channelDrawerVisible"
      :title="editingIndex === -1 ? '新增渠道' : '编辑渠道'"
      :size="isMobile ? '100%' : '720px'"
      class="channel-editor-drawer"
      :before-close="handleChannelDrawerBeforeClose"
    >
      <el-form label-position="top" :model="channelDraft">
        <el-row :gutter="12">
          <el-col :span="12">
            <el-form-item>
              <template #label>
                <span>启用</span>
              </template>
              <el-switch v-model="channelDraft.enabled" />
            </el-form-item>
          </el-col>
          <el-col v-if="supportsApplyPatchPromptCompat(channelDraft.type)" :span="24">
            <el-form-item>
              <template #label>
                <span class="form-label-with-tip">
                  <span>兼容 apply_patch 提示词</span>
                  <el-tooltip content="将补丁类提示词改写为上游更容易接受的格式，降低 apply_patch 指令被拒绝的概率。" placement="top">
                    <el-icon class="form-label-tip"><Warning /></el-icon>
                  </el-tooltip>
                </span>
              </template>
              <el-switch
                v-model="compatTexts.enable_apply_patch_prompt_compat"
                active-text="开启"
                inactive-text="关闭"
              />
            </el-form-item>
          </el-col>
          <el-col v-if="supportsPreserveThinkingHistory(channelDraft.type)" :span="24">
            <el-form-item>
              <template #label>
                <span class="form-label-with-tip">
                  <span>保留思考历史 (preserve_thinking_history)</span>
                  <el-tooltip content="透传并恢复思考相关内容，尽量保持多轮请求中的推理上下文连续。" placement="top">
                    <el-icon class="form-label-tip"><Warning /></el-icon>
                  </el-tooltip>
                </span>
              </template>
             <el-switch
               v-model="compatTexts.preserve_thinking_history"
               active-text="开启"
               inactive-text="关闭"
             />
            <div class="text-muted" style="margin-top: 4px; font-size: 12px">
              {{ preserveThinkingHistoryHint }}
            </div>
           </el-form-item>
         </el-col>
          <el-col :span="12">
            <el-form-item label="名称">
              <el-input v-model="channelDraft.name" />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="分组">
              <el-input v-model="channelDraft.group_name" placeholder="未分组" />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="服务类型">
              <el-select v-model="channelDraft.type" class="full-width" @change="handleChannelTypeChange">
                <el-option label="responses" value="responses" />
                <el-option label="chat" value="chat" />
                <el-option label="messages" value="messages" />
                <el-option label="images" value="images" />
              </el-select>
            </el-form-item>
          </el-col>
          <el-col v-if="isImagesChannel(channelDraft)" :span="12">
            <el-form-item label="图片 API 方言">
              <el-select v-model="compatTexts.images_api_dialect" class="full-width">
                <el-option label="OpenAI Images API" value="openai" />
                <el-option label="xAI Images API" value="xai" />
              </el-select>
              <div class="text-muted" style="margin-top: 4px; font-size: 12px">
                首版 generation / edit 均使用非流式请求
              </div>
            </el-form-item>
          </el-col>
          <el-col v-if="!isImagesChannel(channelDraft)" :span="12">
            <el-form-item label="Multi-Agent v2">
              <el-select v-model="compatTexts.multi_agent_v2_mode" class="full-width">
                <el-option label="自动" value="auto" />
                <el-option label="透传" value="passthrough" />
                <el-option label="降级" value="downgrade" />
                <el-option label="拒绝" value="reject" />
              </el-select>
              <div class="text-muted" style="margin-top: 4px; font-size: 12px">
                自动：官方 Responses 透传，chat/messages 自动降级，其他 Responses 渠道拒绝；降级保留客户端侧明文 agent_message，官方密文替换为占位说明
              </div>
            </el-form-item>
          </el-col>
          <el-col v-if="channelDraft.type === 'responses'" :span="12">
            <el-form-item label="Responses WS 模式">
              <el-select v-model="compatTexts.ws_mode" class="full-width">
                <el-option label="自动探测" value="auto" />
                <el-option label="上下文池" value="context_pool" />
                <el-option label="透传" value="passthrough" />
                <el-option label="关闭" value="off" />
              </el-select>
              <div class="text-muted" style="margin-top: 4px; font-size: 12px">
                自动探测失败会回退 HTTP；上下文池强制复用上游 WebSocket；透传仅用于入站 Responses WebSocket
              </div>
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="认证方式">
              <el-select v-model="channelDraft.auth_mode" class="full-width">
                <el-option label="配置 Key" value="config" />
                <el-option label="无" value="none" />
              </el-select>
            </el-form-item>
          </el-col>
          <el-col :span="24">
            <el-form-item label="Base URL">
              <el-input v-model="channelDraft.baseurl" placeholder="https://example.com/v1" />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="API Key">
              <el-input v-model="channelDraft.apikey" type="password" show-password />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="超时秒数">
              <el-input-number v-model="channelDraft.timeout_seconds" :min="1" class="full-width" />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="熔断时间（秒）">
              <el-input-number
                v-model="channelDraft.circuit_break_duration_seconds"
                :min="0"
                :step="1"
                step-strictly
                class="full-width"
              />
              <div class="text-muted" style="margin-top: 4px; font-size: 12px">
                0 表示不标记熔断状态
              </div>
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="重试次数">
              <el-input-number
                v-model="channelDraft.retry_count"
                :min="0"
                :step="1"
                step-strictly
                :disabled="isImagesChannel(channelDraft)"
                class="full-width"
              />
              <div v-if="isImagesChannel(channelDraft)" class="text-muted" style="margin-top: 4px; font-size: 12px">
                图片 generation / edit 不自动重试，固定为 0
              </div>
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="优先级">
              <el-input-number
                v-model="channelDraft.priority"
                :min="0"
                :step="1"
                step-strictly
                class="full-width"
              />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item label="容量">
              <el-input-number
                v-model="channelDraft.capacity"
                :min="1"
                :step="1"
                step-strictly
                class="full-width"
              />
            </el-form-item>
          </el-col>
        </el-row>

        <el-divider content-position="left">请求头</el-divider>
        <el-input v-model="headersText" type="textarea" :rows="4" placeholder="{&quot;X-Test&quot;:&quot;yes&quot;}" />
        <div class="text-muted" style="margin-top: 8px; font-size: 12px; line-height: 1.6">
          请求头值支持 <code v-pre>{{session_id}}</code> 占位符：优先使用请求中的会话标识，缺失时按请求生成随机会话 ID。
        </div>

        <el-divider content-position="left">模型映射</el-divider>
        <el-table v-if="!isMobile" :data="channelDraft.models" empty-text="暂无模型映射">
          <el-table-column label="请求模型">
            <template #default="{ row }">
              <el-input v-model="row.model" />
            </template>
          </el-table-column>
          <el-table-column label="上游模型">
            <template #default="{ row }">
              <el-input v-model="row.upstream_model" />
            </template>
          </el-table-column>
          <el-table-column width="90">
            <template #default="{ $index }">
              <el-button type="danger" :icon="Delete" circle @click="channelDraft.models.splice($index, 1)" />
            </template>
          </el-table-column>
        </el-table>
        <div v-else class="model-mapping-list">
          <div v-if="channelDraft.models.length === 0" class="model-mapping-empty">暂无模型映射</div>
          <div v-for="(mapping, mappingIndex) in channelDraft.models" :key="mappingIndex" class="model-mapping-card">
            <div class="model-mapping-card__field">
              <span>请求模型</span>
              <el-input v-model="mapping.model" autocomplete="off" />
            </div>
            <div class="model-mapping-card__field">
              <span>上游模型</span>
              <el-input v-model="mapping.upstream_model" autocomplete="off" />
            </div>
            <el-button
              type="danger"
              plain
              :icon="Delete"
              @click="channelDraft.models.splice(mappingIndex, 1)"
            >
              删除映射
            </el-button>
          </div>
        </div>
        <el-button style="margin-top: 8px" :icon="Plus" @click="channelDraft.models.push(defaultModelMapping())">
          添加模型
        </el-button>
        <el-button style="margin-top: 8px; margin-left: 8px" :loading="discoverLoading" @click="discoverModels">
          发现模型
        </el-button>
        <el-button style="margin-top: 8px; margin-left: 8px" @click="openBatchEdit">
          批量编辑
        </el-button>

        <el-divider content-position="left">兼容规则</el-divider>
        <el-row :gutter="12">
          <el-col :span="12">
            <el-form-item>
              <template #label>
                <span class="form-label-with-tip">
                  <span>rename_params</span>
                  <el-tooltip content="将请求参数名重命名后再发给上游。每行一个 from=to 映射。" placement="top">
                    <el-icon class="form-label-tip"><Warning /></el-icon>
                  </el-tooltip>
                </span>
              </template>
              <el-input v-model="compatTexts.rename_params" type="textarea" :rows="4" placeholder="from=to" />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item>
              <template #label>
                <span class="form-label-with-tip">
                  <span>drop_params</span>
                  <el-tooltip content="丢弃指定请求参数，避免把上游不支持或不需要的参数发出去。每行一个参数名。" placement="top">
                    <el-icon class="form-label-tip"><Warning /></el-icon>
                  </el-tooltip>
                </span>
              </template>
              <el-input v-model="compatTexts.drop_params" type="textarea" :rows="4" placeholder="每行一个参数" />
            </el-form-item>
          </el-col>
          <el-col v-if="!isImagesChannel(channelDraft)" :span="12">
            <el-form-item>
              <template #label>
                <span class="form-label-with-tip">
                  <span>drop_tool_types</span>
                  <el-tooltip content="丢弃指定工具类型，防止向不兼容的上游传递对应工具定义。每行一个工具类型。" placement="top">
                    <el-icon class="form-label-tip"><Warning /></el-icon>
                  </el-tooltip>
                </span>
              </template>
              <el-input v-model="compatTexts.drop_tool_types" type="textarea" :rows="4" placeholder="image_generation&#10;image_generation_call" />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item>
              <template #label>
                <span class="form-label-with-tip">
                  <span>force_params</span>
                  <el-tooltip content="强制覆盖请求参数，即使调用方已传值也会被这里的配置替换。每行一个 name=value。" placement="top">
                    <el-icon class="form-label-tip"><Warning /></el-icon>
                  </el-tooltip>
                </span>
              </template>
              <el-input v-model="compatTexts.force_params" type="textarea" :rows="4" placeholder="name={&quot;type&quot;:&quot;text&quot;}" />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item>
              <template #label>
                <span class="form-label-with-tip">
                  <span>default_params</span>
                  <el-tooltip content="为缺失参数补默认值；只有调用方未传该参数时才会生效。每行一个 name=value。" placement="top">
                    <el-icon class="form-label-tip"><Warning /></el-icon>
                  </el-tooltip>
                </span>
              </template>
              <el-input v-model="compatTexts.default_params" type="textarea" :rows="4" placeholder="temperature=0.2" />
            </el-form-item>
          </el-col>
          <el-col :span="24">
            <el-form-item>
              <template #label>
                <span class="form-label-with-tip">
                  <span>unsupported_params</span>
                  <el-tooltip content="声明上游不支持的参数，命中后可提前过滤或提示，避免请求直接失败。每行一个参数名。" placement="top">
                    <el-icon class="form-label-tip"><Warning /></el-icon>
                  </el-tooltip>
                </span>
              </template>
              <el-input v-model="compatTexts.unsupported_params" type="textarea" :rows="3" placeholder="每行一个参数" />
            </el-form-item>
          </el-col>
        </el-row>
      </el-form>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="requestCloseChannelDrawer">取消</el-button>
          <el-button type="primary" :loading="saveLoading" @click="saveChannel">保存渠道</el-button>
        </div>
      </template>
    </el-drawer>

    <el-dialog
      v-model="discoverModelsVisible"
      title="发现模型"
      width="720px"
      :fullscreen="isMobile"
      class="channel-mobile-dialog discover-models-dialog"
    >
      <el-table
        v-if="!isMobile"
        ref="discoveredModelsTableRef"
        :data="discoveredModelRows"
        row-key="model"
        max-height="420"
        empty-text="未发现模型"
        @selection-change="handleDiscoveredModelSelectionChange"
      >
        <el-table-column type="selection" width="48" :selectable="isDiscoveredModelSelectable" />
        <el-table-column prop="model" label="模型" min-width="260" show-overflow-tooltip />
        <el-table-column label="映射状态" width="120">
          <template #default="{ row }">
            <el-tag :type="row.exists ? 'info' : 'success'">
              {{ row.exists ? "已存在" : "可添加" }}
            </el-tag>
          </template>
        </el-table-column>
      </el-table>
      <div v-else class="discover-model-list">
        <div v-if="discoveredModelRows.length === 0" class="model-mapping-empty">未发现模型</div>
        <div v-for="row in discoveredModelRows" :key="row.model" class="discover-model-card">
          <el-checkbox
            :model-value="isDiscoveredModelSelected(row.model)"
            :disabled="row.exists"
            @change="(checked) => setDiscoveredModelSelection(row, checked)"
          />
          <span class="discover-model-card__name">{{ row.model }}</span>
          <el-tag size="small" :type="row.exists ? 'info' : 'success'">
            {{ row.exists ? "已存在" : "可添加" }}
          </el-tag>
        </div>
      </div>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="discoverModelsVisible = false">取消</el-button>
          <el-button
            type="primary"
            :disabled="selectedDiscoveredModels.length === 0"
            @click="addSelectedModels"
          >
            添加到模型映射
          </el-button>
        </div>
      </template>
    </el-dialog>

    <el-dialog
      v-model="batchEditVisible"
      title="批量编辑模型映射"
      width="640px"
      :fullscreen="isMobile"
      class="channel-mobile-dialog"
      :before-close="handleBatchEditBeforeClose"
    >
      <el-input
        v-model="batchEditText"
        type="textarea"
        :rows="16"
        placeholder="每行一个映射，格式：请求模型,上游模型&#10;例如：&#10;gpt-4o,gpt-4o-2024-08-06&#10;claude-3-5-sonnet,claude-3-5-sonnet-20241022"
      />
      <template #footer>
        <div class="drawer-footer">
          <el-button @click="requestCloseBatchEdit">取消</el-button>
          <el-button type="primary" @click="applyBatchEdit">确定</el-button>
        </div>
      </template>
    </el-dialog>

    <el-dialog
      v-model="channelPricingVisible"
      :title="channelPricingTitle"
      width="1080px"
      :fullscreen="isMobile"
      class="channel-mobile-dialog channel-pricing-dialog"
    >
      <el-table
        v-if="!isMobile"
        v-loading="channelPricingLoading"
        :data="channelPricingRows"
        :row-key="channelPricingRowKey"
        max-height="520"
        empty-text="暂无上游模型"
      >
        <el-table-column prop="request_model" label="请求模型" min-width="190" show-overflow-tooltip />
        <el-table-column prop="upstream_model" label="上游模型" min-width="190" show-overflow-tooltip />
        <el-table-column label="状态" width="110">
          <template #default="{ row }">
            <el-tag :type="row.overridden ? 'warning' : 'info'">
              {{ row.overridden ? "覆盖全局" : "继承全局" }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="模型信息" min-width="260" show-overflow-tooltip>
          <template #default="{ row }">
            {{ formatChannelPricingModel(row) }}
          </template>
        </el-table-column>
        <el-table-column label="上下文窗口" width="130" align="right">
          <template #default="{ row }">{{ contextWindowSummary(effectiveChannelModel(row)) }}</template>
        </el-table-column>
        <el-table-column label="输入" width="115" align="right">
          <template #default="{ row }">{{ pricingRuleSummary(effectiveChannelModel(row), "input") }}</template>
        </el-table-column>
        <el-table-column label="输出" width="115" align="right">
          <template #default="{ row }">{{ pricingRuleSummary(effectiveChannelModel(row), "output") }}</template>
        </el-table-column>
        <el-table-column label="缓存写" width="115" align="right">
          <template #default="{ row }">{{ pricingRuleSummary(effectiveChannelModel(row), "cache_write") }}</template>
        </el-table-column>
        <el-table-column label="缓存读" width="115" align="right">
          <template #default="{ row }">{{ pricingRuleSummary(effectiveChannelModel(row), "cache_read") }}</template>
        </el-table-column>
        <el-table-column label="Catalog" width="100" align="center">
          <template #default="{ row }">
            <el-tag size="small" :type="row.overridden ? 'warning' : 'info'">
              {{ catalogSourceLabel(row) }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="210" align="center" fixed="right">
          <template #default="{ row }">
            <div class="inline-actions channel-table-actions">
              <el-button size="small" :icon="Edit" @click="openChannelPricingEditor(row)">编辑</el-button>
              <el-popconfirm
                v-if="row.overridden && row.override_model?.id"
                title="恢复为全局配置？"
                @confirm="restoreChannelPricing(row)"
              >
                <template #reference>
                  <el-button
                    size="small"
                    :icon="Refresh"
                    :loading="channelPricingRestoringId === row.override_model.id"
                  >
                    恢复默认
                  </el-button>
                </template>
              </el-popconfirm>
            </div>
          </template>
        </el-table-column>
      </el-table>
      <div v-else v-loading="channelPricingLoading" class="pricing-model-list">
        <div v-if="channelPricingRows.length === 0" class="model-mapping-empty">暂无上游模型</div>
        <article v-for="row in channelPricingRows" :key="channelPricingRowKey(row)" class="pricing-model-card">
          <div class="pricing-model-card__header">
            <strong>{{ row.request_model }}</strong>
            <el-tag size="small" :type="row.overridden ? 'warning' : 'info'">
              {{ row.overridden ? "覆盖全局" : "继承全局" }}
            </el-tag>
          </div>
          <div class="pricing-model-card__info">上游模型：{{ row.upstream_model || "-" }}</div>
          <div class="pricing-model-card__info">{{ formatChannelPricingModel(row) }}</div>
          <div class="pricing-model-card__info">上下文窗口：{{ contextWindowSummary(effectiveChannelModel(row)) }}</div>
          <div class="pricing-model-card__info">Catalog：{{ catalogSourceLabel(row) }}</div>
          <dl class="pricing-model-card__rules">
            <div><dt>输入</dt><dd>{{ pricingRuleSummary(effectiveChannelModel(row), "input") }}</dd></div>
            <div><dt>输出</dt><dd>{{ pricingRuleSummary(effectiveChannelModel(row), "output") }}</dd></div>
            <div><dt>缓存写</dt><dd>{{ pricingRuleSummary(effectiveChannelModel(row), "cache_write") }}</dd></div>
            <div><dt>缓存读</dt><dd>{{ pricingRuleSummary(effectiveChannelModel(row), "cache_read") }}</dd></div>
          </dl>
          <div class="mobile-channel-card__actions">
            <el-button size="small" :icon="Edit" @click="openChannelPricingEditor(row)">编辑</el-button>
            <el-popconfirm
              v-if="row.overridden && row.override_model?.id"
              title="恢复为全局配置？"
              @confirm="restoreChannelPricing(row)"
            >
              <template #reference>
                <el-button
                  size="small"
                  :icon="Refresh"
                  :loading="channelPricingRestoringId === row.override_model.id"
                >
                  恢复默认
                </el-button>
              </template>
            </el-popconfirm>
          </div>
        </article>
      </div>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="channelPricingVisible = false">关闭</el-button>
          <el-button :icon="Refresh" :loading="channelPricingLoading" @click="loadChannelPricingRows">刷新</el-button>
        </div>
      </template>
    </el-dialog>

    <el-dialog
      v-model="channelPricingEditorVisible"
      :title="channelPricingEditorTitle"
      width="880px"
      :fullscreen="isMobile"
      class="model-editor-dialog"
      append-to-body
      :before-close="handleChannelPricingEditorBeforeClose"
    >
      <ModelEditorForm
        :draft="channelPricingDraft"
        :providers="modelProviders"
        :is-mobile="isMobile"
        v-model:catalog-text="channelPricingCatalogText"
        channel
      />

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="requestCloseChannelPricingEditor">取消</el-button>
          <el-button type="primary" :loading="channelPricingSaving" @click="saveChannelPricing">保存</el-button>
        </div>
      </template>
    </el-dialog>

    <el-dialog
      v-model="bulkEditVisible"
      title="批量编辑渠道"
      width="640px"
      :fullscreen="isMobile"
      class="channel-mobile-dialog"
      :before-close="handleBulkEditBeforeClose"
    >
      <el-alert
        class="bulk-edit-alert"
        type="info"
        :title="`将修改 ${selectedChannels.length} 个渠道`"
        show-icon
        :closable="false"
      />
      <div class="bulk-edit-grid">
        <div class="bulk-edit-row">
          <el-checkbox v-model="bulkEditFields.group_name">分组</el-checkbox>
          <el-input
            v-model="bulkEditDraft.group_name"
            :disabled="!bulkEditFields.group_name"
            placeholder="未分组"
          />
        </div>
        <div class="bulk-edit-row">
          <el-checkbox v-model="bulkEditFields.enabled">启用状态</el-checkbox>
          <el-switch
            v-model="bulkEditDraft.enabled"
            :disabled="!bulkEditFields.enabled"
            inline-prompt
            active-text="启用"
            inactive-text="停用"
            :width="56"
          />
        </div>
        <div class="bulk-edit-row">
          <el-checkbox v-model="bulkEditFields.priority">优先级</el-checkbox>
          <el-input-number
            v-model="bulkEditDraft.priority"
            :disabled="!bulkEditFields.priority"
            :min="0"
            :step="1"
            step-strictly
            class="full-width"
          />
        </div>
        <div class="bulk-edit-row">
          <el-checkbox v-model="bulkEditFields.capacity">容量</el-checkbox>
          <el-input-number
            v-model="bulkEditDraft.capacity"
            :disabled="!bulkEditFields.capacity"
            :min="1"
            :step="1"
            step-strictly
            class="full-width"
          />
        </div>
        <div class="bulk-edit-row">
          <el-checkbox v-model="bulkEditFields.timeout_seconds">超时秒数</el-checkbox>
          <el-input-number
            v-model="bulkEditDraft.timeout_seconds"
            :disabled="!bulkEditFields.timeout_seconds"
            :min="1"
            :step="1"
            step-strictly
            class="full-width"
          />
        </div>
        <div class="bulk-edit-row">
          <el-checkbox v-model="bulkEditFields.retry_count" :disabled="selectedChannelsContainImages">重试次数</el-checkbox>
          <el-input-number
            v-model="bulkEditDraft.retry_count"
            :disabled="selectedChannelsContainImages || !bulkEditFields.retry_count"
            :min="0"
            :step="1"
            step-strictly
            class="full-width"
          />
        </div>
        <div class="bulk-edit-row">
          <el-checkbox v-model="bulkEditFields.circuit_break_duration_seconds">熔断时间</el-checkbox>
          <el-input-number
            v-model="bulkEditDraft.circuit_break_duration_seconds"
            :disabled="!bulkEditFields.circuit_break_duration_seconds"
            :min="0"
            :step="1"
            step-strictly
            class="full-width"
          />
        </div>
      </div>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="requestCloseBulkEdit">取消</el-button>
          <el-button type="primary" :loading="bulkEditSaving" @click="applyBulkChannelEdit">应用修改</el-button>
        </div>
      </template>
    </el-dialog>

    <!-- 批量测试 Dialog -->
    <el-dialog
      v-model="bulkTestVisible"
      title="批量测试渠道"
      width="960px"
      :fullscreen="isMobile"
      class="channel-mobile-dialog bulk-test-dialog"
      :close-on-click-modal="!bulkTestRunning"
      :before-close="handleBulkTestBeforeClose"
    >
      <el-form label-position="top" :model="bulkTestForm" class="channel-test-form">
        <el-row :gutter="12">
          <el-col :span="12" :xs="24">
            <el-form-item label="提示词">
              <el-input
                v-model="bulkTestForm.prompt"
                type="textarea"
                :rows="3"
                placeholder="请输入用于测试连接的提示词"
              />
            </el-form-item>
          </el-col>
          <el-col :span="6" :xs="24">
            <el-form-item label="最大输出 Tokens">
              <el-input-number
                v-model="bulkTestForm.max_output_tokens"
                :min="1"
                :step="1"
                step-strictly
                class="full-width"
              />
            </el-form-item>
          </el-col>
          <el-col :span="6" :xs="24">
            <el-form-item label="并发数">
              <el-input-number
                v-model="bulkTestForm.concurrency"
                :min="1"
                :max="10"
                :step="1"
                step-strictly
                class="full-width"
              />
            </el-form-item>
          </el-col>
        </el-row>
      </el-form>

      <div class="bulk-test-summary">
        <el-tag type="info">总数 {{ bulkTestSummary.total }}</el-tag>
        <el-tag type="success">成功 {{ bulkTestSummary.success }}</el-tag>
        <el-tag type="danger">失败 {{ bulkTestSummary.error }}</el-tag>
        <el-tag type="warning">测试中 {{ bulkTestSummary.running }}</el-tag>
        <el-tag type="info">等待 {{ bulkTestSummary.pending }}</el-tag>
        <el-tag v-if="bulkTestSummary.cancelled" type="info">取消 {{ bulkTestSummary.cancelled }}</el-tag>
      </div>

      <el-table
        v-if="!isMobile"
        :data="bulkTestRows"
        row-key="key"
        max-height="460"
        class="bulk-test-table"
        empty-text="暂无测试渠道"
      >
        <el-table-column prop="channel.name" label="渠道" min-width="150" show-overflow-tooltip>
          <template #default="{ row }">
            {{ row.channel.name || row.channel.id }}
          </template>
        </el-table-column>
        <el-table-column prop="channel.type" label="服务类型" width="110">
          <template #default="{ row }">
            <el-tag>{{ row.channel.type }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="model" label="模型" min-width="170" show-overflow-tooltip>
          <template #default="{ row }">
            <el-select
              v-model="row.model"
              size="small"
              filterable
              allow-create
              default-first-option
              placeholder="选择模型"
              class="bulk-test-model-select"
            >
              <el-option
                v-for="model in row.modelOptions"
                :key="model"
                :label="model"
                :value="model"
              />
            </el-select>
          </template>
        </el-table-column>
        <el-table-column label="状态" width="100">
          <template #default="{ row }">
            <el-tag :type="bulkTestStatusTagType(row.status)">
              {{ formatBulkTestStatus(row.status) }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="耗时" width="100">
          <template #default="{ row }">
            {{ displayMs(row.result?.duration_ms) }}
          </template>
        </el-table-column>
        <el-table-column label="结果" min-width="260">
          <template #default="{ row }">
            <div class="bulk-test-output">{{ formatBulkTestResult(row) }}</div>
          </template>
        </el-table-column>
      </el-table>
      <div v-else class="bulk-test-card-list">
        <div v-if="bulkTestRows.length === 0" class="model-mapping-empty">暂无测试渠道</div>
        <article v-for="row in bulkTestRows" :key="row.key" class="bulk-test-card">
          <div class="bulk-test-card__header">
            <strong>{{ row.channel.name || row.channel.id }}</strong>
            <el-tag size="small" :type="bulkTestStatusTagType(row.status)">
              {{ formatBulkTestStatus(row.status) }}
            </el-tag>
          </div>
          <dl class="bulk-test-card__details">
           <div><dt>服务类型</dt><dd>{{ row.channel.type }}</dd></div>
            <div><dt>模型</dt><dd>
              <el-select
                v-model="row.model"
                size="small"
                filterable
                allow-create
                default-first-option
                placeholder="选择模型"
                class="bulk-test-model-select"
              >
                <el-option
                  v-for="model in row.modelOptions"
                  :key="model"
                  :label="model"
                  :value="model"
                />
              </el-select>
            </dd></div>
           <div><dt>耗时</dt><dd>{{ displayMs(row.result?.duration_ms) }}</dd></div>
          </dl>
          <div class="bulk-test-output">{{ formatBulkTestResult(row) }}</div>
        </article>
      </div>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="closeBulkTestDialog">关闭</el-button>
          <el-button v-if="bulkTestRunning" type="warning" @click="cancelBulkChannelTest">取消测试</el-button>
          <el-button
            type="primary"
            :loading="bulkTestRunning"
            :disabled="bulkTestRows.length === 0"
            @click="runBulkChannelTests"
          >
            {{ bulkTestRunButtonText }}
          </el-button>
        </div>
      </template>
    </el-dialog>

    <!-- 渠道测试 Dialog -->
    <el-dialog
      v-model="channelTestVisible"
      :title="channelTestTitle"
      width="640px"
      :fullscreen="isMobile"
      class="channel-mobile-dialog channel-test-dialog"
      @closed="handleChannelTestClosed"
    >
      <el-descriptions v-if="testingChannel" :column="isMobile ? 1 : 2" border class="channel-test-summary">
        <el-descriptions-item label="渠道">{{ testingChannel.name || testingChannel.id }}</el-descriptions-item>
        <el-descriptions-item label="服务类型">{{ testingChannel.type }}</el-descriptions-item>
        <el-descriptions-item label="ID">{{ testingChannel.id }}</el-descriptions-item>
        <el-descriptions-item label="状态">
          {{ testingChannel.enabled === false ? "停用" : "启用" }}
        </el-descriptions-item>
      </el-descriptions>

      <el-form label-position="top" :model="channelTestForm" class="channel-test-form">
        <el-form-item label="模型">
          <el-autocomplete
            v-model="channelTestForm.model"
            :fetch-suggestions="channelTestModelSuggestions"
            clearable
            class="full-width"
            placeholder="选择或输入模型"
          />
        </el-form-item>
        <el-form-item label="提示词">
          <el-input
            v-model="channelTestForm.prompt"
            type="textarea"
            :rows="4"
            placeholder="请输入用于测试连接的提示词"
          />
        </el-form-item>
      </el-form>

      <el-alert
        v-if="testResult"
        class="channel-test-result"
        :title="getChannelTestAlertTitle(testResult)"
        :type="getChannelTestAlertType(testResult)"
        show-icon
        :closable="false"
      >
        <div class="channel-test-result__meta">
          <span v-if="testResult.duration_ms !== undefined">耗时 {{ displayMs(testResult.duration_ms) }}</span>
        </div>
        <div class="channel-test-output">{{ formatChannelTestResult(testResult) }}</div>
      </el-alert>

      <el-collapse
        v-if="hasChannelTestDetails(testResult)"
        class="channel-test-details"
      >
        <el-collapse-item title="响应详情" name="details">
          <div class="channel-test-detail-grid">
            <div v-if="testResult.details" class="channel-test-detail-section">
              <div class="channel-test-detail-title">测试信息</div>
              <pre class="channel-test-json">{{ formatChannelTestJson(channelTestSummaryDetails(testResult)) }}</pre>
            </div>
            <div v-if="testResult.details?.upstream_response" class="channel-test-detail-section">
              <div class="channel-test-detail-title">上游响应</div>
              <pre class="channel-test-json">{{ formatChannelTestJson(testResult.details.upstream_response) }}</pre>
            </div>
            <div v-if="testResult.details?.error_response" class="channel-test-detail-section">
              <div class="channel-test-detail-title">错误响应</div>
              <pre class="channel-test-json">{{ formatChannelTestJson(testResult.details.error_response) }}</pre>
            </div>
            <div v-if="testResult.details?.upstream_request" class="channel-test-detail-section">
              <div class="channel-test-detail-title">上游请求</div>
              <pre class="channel-test-json">{{ formatChannelTestJson(testResult.details.upstream_request) }}</pre>
            </div>
            <div v-if="testResult.raw_events?.length" class="channel-test-detail-section">
              <div class="channel-test-detail-title">原始事件</div>
              <pre class="channel-test-json">{{ formatChannelTestJson(testResult.raw_events) }}</pre>
            </div>
          </div>
        </el-collapse-item>
      </el-collapse>

      <template #footer>
        <div class="drawer-footer">
          <el-button @click="closeChannelTest">关闭</el-button>
          <el-button type="primary" :loading="testLoading" @click="testChannel">测试连接</el-button>
        </div>
      </template>
    </el-dialog>
  </div>
</template>

<script setup>
import { ref, reactive, computed, watch, nextTick, onMounted, onBeforeUnmount } from "vue";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { ElMessageBox } from "element-plus/es/components/message-box/index.mjs";
import ModelEditorForm from "@/modules/model-catalog/components/ModelEditorForm.vue";
import { effectiveChannelModel } from "@/modules/model-catalog/state/modelEditorState.js";
import { useSessionStore } from "@/modules/auth/stores/session";
import { useMediaQuery } from "@/shared/composables/useMediaQuery";
import { useUnsavedChanges } from "@/shared/composables/useUnsavedChanges";
import { createGenerationGuard, createRequestScope, isAbortError } from "@/shared/utils/async";
import {
  Connection,
  Delete,
  Download,
  DocumentCopy,
  Edit,
  MoreFilled,
  Plus,
  Refresh,
  Setting,
  Upload,
  Warning,
} from "@element-plus/icons-vue";
import {
  applyChannelTypeContract,
  canUseChatStreamTest,
  isImagesChannel
} from "../state/channelImagesState.js";
import {
  formatChannelTestResult,
  getChannelTestAlertTitle,
  getChannelTestAlertType
} from "../state/channelTestState.js";
import {
  buildChannelFromDraft,
  buildChannelTestPayload,
  createCompatTexts,
  defaultChannel,
  handleChannelTypeChange as applyDraftChannelTypeContract,
  supportsApplyPatchPromptCompat,
  supportsPreserveThinkingHistory,
  toChannelDraft,
  validateChannelDraft
} from "../state/channelDraft";
import {
  buildSuggestions,
  defaultModelMapping,
  displayMs,
  formatCapacityStatus,
  formatHealthStatus,
  formatJson,
  healthStatusTagType,
  nextChannelPriority,
  normalizeGroupNameText,
  normalizeModels,
  uniqueStringList
} from "../state/channelValues";
import { buildGroupedChannelSections } from "../state/channelGrouping";
import { createEditSnapshot, isEditSnapshotDirty } from "../state/channelEditSnapshot";
import {
  buildChannelTestRequest,
  bulkTestStatusTagType,
  channelTestSummaryDetails,
  formatBulkTestResult,
  formatBulkTestStatus,
  formatChannelTestJson,
  hasChannelTestDetails
} from "../state/channelDiagnostics";
import {
  catalogSourceLabel,
  channelPricingRowKey,
  contextWindowSummary,
  formatChannelPricingModel,
  pricingRuleSummary
} from "../state/channelPricing";
import { discoverChannelModels } from "../api/channels";
import { useChannelList } from "../composables/useChannelList";
import { useChannelRuntime } from "../composables/useChannelRuntime";
import {
  useChannelBulkDiagnostics,
  useChannelDiagnostics
} from "../composables/useChannelDiagnostics";
import { useChannelPricing } from "../composables/useChannelPricing";

// 过渡期保留：路由仍通过 props 注入 api / isSuperadmin，页面已改为直接 import 领域 API
// 与 session store；该声明由集成阶段随 routes.ts 的过渡适配器一并移除。
const session = useSessionStore();

// --- 渠道列表：加载 / 保存 / 启停 / 排序 / 导入导出 / 批量编辑 ---
const channelList = useChannelList({ onChannelsChanged: reconcileSelectedChannels });
const channels = channelList.channels;
const configLoading = channelList.loading;
const saveLoading = channelList.saveLoading;
const bulkEditVisible = channelList.bulkEditVisible;
const bulkEditSaving = channelList.bulkEditSaving;
const bulkEditFields = channelList.bulkEditFields;
const bulkEditDraft = channelList.bulkEditDraft;
const resetChannelHealthLoadingId = channelList.resetHealthLoadingId;
const importChannelsInput = channelList.importInput;

// --- 渠道运行时 SSE（列表返回后才启动；离开页面即停止）---
const channelRuntime = useChannelRuntime({
  onPayload: (payload) => channelList.applyRuntimePayload(payload)
});

// --- 单项诊断（AbortController + 代次守卫；关闭弹窗/切换对象/卸载时取消）---
const singleDiagnostics = useChannelDiagnostics();
const testResult = singleDiagnostics.result;
const testLoading = singleDiagnostics.loading;
const channelTestVisible = ref(false);
const testingChannel = ref(null);
const channelTestForm = reactive({ model: "", prompt: "你好" });

// --- 批量诊断（并发 worker + 取消）---
const bulkDiagnostics = useChannelBulkDiagnostics();
const bulkTestVisible = bulkDiagnostics.visible;
const bulkTestRunning = bulkDiagnostics.running;
const bulkTestRows = bulkDiagnostics.rows;
const bulkTestForm = bulkDiagnostics.form;
const bulkTestSummary = bulkDiagnostics.summary;
const bulkTestRunButtonText = bulkDiagnostics.runButtonText;

// --- 渠道模型定价编辑 ---
const pricing = useChannelPricing();
const channelPricingVisible = pricing.visible;
const channelPricingEditorVisible = pricing.editorVisible;
const channelPricingLoading = pricing.loading;
const channelPricingSaving = pricing.saving;
const channelPricingRestoringId = pricing.restoringId;
const channelPricingRows = pricing.rows;
const channelPricingChannel = pricing.channel;
const channelPricingCatalogText = pricing.catalogText;
const channelPricingDraft = pricing.draft;
const modelProviders = pricing.providers;
const channelPricingEditorDirty = pricing.editorDirty;

// --- 渠道编辑抽屉草稿 ---
const discoverLoading = ref(false);
const channelDrawerVisible = ref(false);
const editingIndex = ref(-1);
const channelDraft = reactive(defaultChannel());
const headersText = ref("{}");
const compatTexts = reactive(createCompatTexts());
// 打开抽屉时记录快照，只有相对快照发生真实修改才算脏。
const channelEditorSnapshot = ref(null);
const channelEditorDirty = computed(() =>
  isEditSnapshotDirty(channelEditorSnapshot.value, {
    draft: channelDraft,
    compat: compatTexts,
    headers: headersText.value
  })
);

const channelTableRef = ref(null);
const selectedChannels = ref([]);
const channelView = ref("raw");

const discoverModelsVisible = ref(false);
const discoveredModelsTableRef = ref(null);
const discoveredModels = ref([]);
const selectedDiscoveredModels = ref([]);

const batchEditVisible = ref(false);
const batchEditText = ref("");
// 批量编辑模型映射弹窗的打开时文本快照（预填内容本身不算脏）。
const batchEditSnapshot = ref(null);
const batchEditDirty = computed(
  () => batchEditSnapshot.value !== null && batchEditText.value !== batchEditSnapshot.value
);

/**
 * 关闭编辑界面前的统一确认：返回 true 表示可以关闭。
 * 仅在真正有未保存修改时调用，取消时保持打开。
 */
async function confirmDiscardChanges() {
  try {
    await ElMessageBox.confirm("放弃未保存的修改？", "未保存的修改", {
      type: "warning",
      confirmButtonText: "放弃",
      cancelButtonText: "继续编辑"
    });
    return true;
  } catch {
    return false;
  }
}

// 路由离开保护：抽屉 / 批量编辑 / 模型映射文本 / 定价编辑器任一有草稿即拦截。
const channelPageDirty = computed(
  () =>
    channelEditorDirty.value ||
    channelList.bulkEditDirty.value ||
    batchEditDirty.value ||
    channelPricingEditorDirty.value
);
useUnsavedChanges({ isDirty: () => channelPageDirty.value });

// 发现模型请求可被下一次点击替代：取消 + 代次守卫，旧响应不落地。
const discoverScope = createRequestScope();
const discoverGuard = createGenerationGuard();

const isMobile = useMediaQuery("(max-width: 767px)");
const isSmallDesktop = useMediaQuery("(max-width: 1200px)");

// 离开移动端布局时把已选渠道恢复到桌面表格（与迁移前行为一致）。
watch(isMobile, (next, previous) => {
  if (previous && !next) {
    restoreDesktopSelections();
  }
});

watch(channelPricingVisible, (visible) => {
  if (!visible) {
    pricing.close();
  }
});

// --- 渠道列表自定义列 ---
const CHANNEL_COLUMNS_STORAGE_KEY = "opencodex-channel-columns";
const channelColumnDefinitions = [
  { key: "owner_username", label: "所属用户", superadminOnly: true },
  { key: "group_name", label: "分组" },
  { key: "name", label: "名称" },
  { key: "type", label: "服务类型" },
  { key: "baseurl", label: "Base URL" },
  { key: "priority", label: "优先级" },
  { key: "capacity", label: "容量状态" },
  { key: "health_status", label: "健康状态" },
  { key: "enabled", label: "状态开关" }
];

const defaultChannelColumnKeys = channelColumnDefinitions.map((c) => c.key);
const visibleChannelColumnKeys = ref(loadSavedChannelColumns());

function loadSavedChannelColumns() {
  try {
    const saved = localStorage.getItem(CHANNEL_COLUMNS_STORAGE_KEY);
    if (saved) {
      const parsed = JSON.parse(saved);
      if (Array.isArray(parsed)) return parsed;
    }
  } catch {
    // Ignore parse error
  }
  return defaultChannelColumnKeys.slice();
}

watch(visibleChannelColumnKeys, (keys) => {
  try {
    localStorage.setItem(CHANNEL_COLUMNS_STORAGE_KEY, JSON.stringify(keys));
  } catch {
    // Ignore storage error
  }
}, { deep: true });

const availableChannelColumns = computed(() =>
  channelColumnDefinitions.filter((c) => !c.superadminOnly || session.isSuperadmin)
);

function isColumnVisible(key) {
  if (!visibleChannelColumnKeys.value.includes(key)) return false;
  // 方案3：当视口宽度 < 1200px 时，自动折叠/隐藏“所属用户”这一列
  if (key === "owner_username" && isSmallDesktop.value) {
    return false;
  }
  return true;
}

function resetChannelColumns() {
  visibleChannelColumnKeys.value = defaultChannelColumnKeys.slice();
}

const enabledChannelCount = computed(() => channels.value.filter((c) => c.enabled !== false).length);
const selectedChannelIds = computed(() => new Set(selectedChannels.value.map((channel) => channel.id)));
const allMobileChannelsSelected = computed(() =>
  channels.value.length > 0 && channels.value.every((channel) => selectedChannelIds.value.has(channel.id))
);
const someMobileChannelsSelected = computed(() =>
  selectedChannels.value.length > 0 && !allMobileChannelsSelected.value
);
const selectedChannelsContainImages = computed(() => selectedChannels.value.some(isImagesChannel));
const bulkChannelTestDisabledReason = computed(() => {
  if (selectedChannels.value.length === 0) return "请先选择渠道";
  return selectedChannels.value.some(isImagesChannel)
    ? "图片渠道使用 generation / edit 非流式接口，不能使用聊天流批量测试"
    : "";
});
const groupedChannelSections = computed(() => buildGroupedChannelSections(channels.value));
const channelTestModelOptions = computed(() => normalizeModels(testingChannel.value?.models).map((item) => item.model));
const preserveThinkingHistoryHint = computed(() =>
  channelDraft.type === "chat"
    ? "开启后会把历史思考文本作为 assistant.reasoning_content 随请求回传；DeepSeek 等模型在 thinking 模式下要求回传该字段，缺失会被上游拒绝"
    : "开启后会将对端 Anthropic thinking blocks（含签名）编码到 encrypted_content 字段，并在回传时恢复，确保交错思考上下文不丢失"
);
const existingDiscoveredModelNames = computed(() => {
  const names = new Set();
  for (const item of normalizeModels(channelDraft.models)) {
    if (item.model) names.add(item.model);
    if (item.upstream_model) names.add(item.upstream_model);
  }
  return names;
});
const discoveredModelRows = computed(() =>
  discoveredModels.value.map((model) => ({
    model,
    exists: existingDiscoveredModelNames.value.has(model)
  }))
);
const channelTestTitle = computed(() => {
  const name = testingChannel.value?.name || testingChannel.value?.id || "";
  return name ? `测试连接 - ${name}` : "测试连接";
});
const channelPricingTitle = computed(() => {
  const channel = channelPricingChannel.value;
  return channel ? `模型信息 - ${channel.name || channel.id}` : "模型信息";
});
const channelPricingEditorTitle = computed(() => {
  const model = channelPricingDraft.request_model || "";
  return model ? `编辑模型信息 - ${model}` : "编辑模型信息";
});

async function loadChannels() {
  try {
    await channelList.loadChannels();
    selectedChannels.value = [];
    await nextTick();
    channelTableRef.value?.clearSelection();
  } catch (error) {
    ElMessage.error(error.message);
  }
}

function handleChannelSelectionChange(selection) {
  selectedChannels.value = Array.isArray(selection) ? selection : [];
}

function reconcileSelectedChannels() {
  const selectedIds = new Set(selectedChannels.value.map((channel) => channel.id));
  selectedChannels.value = channels.value.filter((channel) => selectedIds.has(channel.id));
}

async function restoreDesktopSelections() {
  const selectedIds = new Set(selectedChannels.value.map((channel) => channel.id));
  const selectedModels = new Set(selectedDiscoveredModels.value);

  if (channelView.value !== "raw") {
    selectedChannels.value = [];
  }

  await nextTick();

  if (channelView.value === "raw" && channelTableRef.value) {
    channelTableRef.value.clearSelection();
    for (const channel of channels.value) {
      if (selectedIds.has(channel.id)) {
        channelTableRef.value.toggleRowSelection(channel, true);
      }
    }
  }

  if (discoverModelsVisible.value && discoveredModelsTableRef.value) {
    discoveredModelsTableRef.value.clearSelection();
    for (const row of discoveredModelRows.value) {
      if (!row.exists && selectedModels.has(row.model)) {
        discoveredModelsTableRef.value.toggleRowSelection(row, true);
      }
    }
  }
}

function isChannelSelected(channel) {
  return selectedChannelIds.value.has(channel?.id);
}

function setMobileChannelSelection(channel, checked) {
  const channelId = channel?.id;
  if (!channelId) {
    return;
  }

  if (checked) {
    if (!selectedChannelIds.value.has(channelId)) {
      selectedChannels.value = [...selectedChannels.value, channel];
    }
    return;
  }

  selectedChannels.value = selectedChannels.value.filter((item) => item.id !== channelId);
}

function toggleAllMobileChannels(checked) {
  selectedChannels.value = checked ? [...channels.value] : [];
}

async function handleChannelViewChange() {
  selectedChannels.value = [];
  await nextTick();
  channelTableRef.value?.clearSelection();
}

function handleGroupedSelectionChange(groupRows, selection) {
  const groupIds = new Set((groupRows || []).map((row) => row.id));
  const selectedInGroup = Array.isArray(selection) ? selection : [];
  selectedChannels.value = [
    ...selectedChannels.value.filter((row) => !groupIds.has(row.id)),
    ...selectedInGroup
  ];
}

// --- 渠道编辑抽屉 ---

function handleChannelTypeChange() {
  applyDraftChannelTypeContract(channelDraft, compatTexts);
}

/** 用当前草稿重建「打开时快照」；打开、正常关闭或保存成功后调用。 */
function resetChannelEditorSnapshot() {
  channelEditorSnapshot.value = createEditSnapshot({
    draft: channelDraft,
    compat: compatTexts,
    headers: headersText.value
  });
}

function openChannelDrawer(channel = null, index = -1) {
  editingIndex.value = index;
  const draftSource = channel || defaultChannel(nextChannelPriority(channels.value));
  Object.assign(channelDraft, toChannelDraft(draftSource));
  headersText.value = formatJson(draftSource.headers || {});
  Object.assign(compatTexts, createCompatTexts(draftSource.compat || {}));
  applyChannelTypeContract(channelDraft, compatTexts);
  // 快照必须在归一化/类型契约处理之后记录，保证「打开未改」不脏。
  resetChannelEditorSnapshot();
  channelDrawerVisible.value = true;
}

function closeChannelDrawer() {
  resetChannelEditorSnapshot();
  channelDrawerVisible.value = false;
}

/** 取消按钮 / X / 遮罩 / Esc 统一入口：脏时先确认，取消则保持打开。 */
async function requestCloseChannelDrawer() {
  if (channelEditorDirty.value && !(await confirmDiscardChanges())) {
    return;
  }
  closeChannelDrawer();
}

function handleChannelDrawerBeforeClose(done) {
  if (!channelEditorDirty.value) {
    closeChannelDrawer();
    done();
    return;
  }
  void confirmDiscardChanges().then((discard) => {
    if (!discard) return;
    closeChannelDrawer();
    done();
  });
}

async function saveChannel() {
  const validationError = validateChannelDraft(channelDraft);
  if (validationError) {
    ElMessage.warning(validationError);
    return;
  }

  try {
    const payload = buildChannelFromDraft(channelDraft, compatTexts, headersText.value);
    await channelList.saveChannel(payload, editingIndex.value === -1 ? "POST" : "PUT");
    closeChannelDrawer();
    ElMessage.success("渠道配置已保存并生效");
    await loadChannels();
  } catch (error) {
    ElMessage.error(error.message);
  }
}

function copyChannel(channel) {
  const newId = `${channel.id || "channel"}-copy-${Date.now()}`;
  const cloned = JSON.parse(JSON.stringify(channel));
  cloned.id = newId;
  openChannelDrawer(cloned, -1);
}

// --- 删除 / 启停 / 重置健康状态 ---

function channelIndexById(channelId) {
  return channels.value.findIndex((channel) => channel.id === channelId);
}

function isChannelToggleSaving(channel, index) {
  return channelList.isToggleSaving(channel, index);
}

async function toggleChannelEnabled(channel, index, enabled) {
  try {
    const nextEnabled = await channelList.toggleChannelEnabled(channel, index, enabled);
    ElMessage.success(nextEnabled ? "渠道已启用" : "渠道已停用");
  } catch (error) {
    ElMessage.error(error.message);
  }
}

async function confirmDeleteChannel(channel) {
  try {
    await ElMessageBox.confirm(
      `确定删除渠道“${channel?.name || channel?.id}”？`,
      "删除渠道",
      {
        type: "warning",
        confirmButtonText: "删除",
        cancelButtonText: "取消"
      }
    );
  } catch {
    return;
  }
  await deleteChannelById(channel.id);
}

async function deleteChannelById(channelId) {
  try {
    await channelList.deleteChannelById(channelId);
    selectedChannels.value = selectedChannels.value.filter((item) => item.id !== channelId);
    await loadChannels();
    ElMessage.success("渠道已删除");
  } catch (error) {
    ElMessage.error(error.message);
  }
}

function canResetChannelHealth(channel) {
  return channel?.health_status === "open" || channel?.health_status === "half_open";
}

async function confirmResetChannelHealth(channel) {
  if (!canResetChannelHealth(channel) || !channel?.id) {
    return;
  }

  try {
    await ElMessageBox.confirm(
      `确认重置渠道“${channel.name || channel.id}”的可用状态吗？`,
      "重置可用状态",
      {
        type: "warning",
        confirmButtonText: "重置",
        cancelButtonText: "取消"
      }
    );
  } catch {
    return;
  }

  try {
    await channelList.resetChannelHealthById(channel.id);
    ElMessage.success("已重置渠道可用状态");
    await loadChannels();
  } catch (error) {
    ElMessage.error(error.message);
  }
}

// --- 导入 / 导出 ---

function exportChannels() {
  channelList.exportChannels();
  ElMessage.success("渠道配置已导出");
}

function triggerImportChannels() {
  channelList.triggerImport();
}

async function handleImportChannelsFile(event) {
  const file = event.target.files?.[0];
  if (!file) return;
  event.target.value = "";
  try {
    await channelList.importChannelsFromFile(file);
    ElMessage.success("渠道配置导入成功");
    await loadChannels();
  } catch (error) {
    ElMessage.error(error.message || "导入失败");
  }
}

// --- 批量编辑 ---

function openBulkChannelEdit() {
  if (selectedChannels.value.length === 0) {
    ElMessage.warning("请先选择渠道");
    return;
  }

  channelList.openBulkEdit(selectedChannels.value);
}

function closeBulkEdit() {
  channelList.resetBulkEdit();
  bulkEditVisible.value = false;
}

/** 批量编辑弹窗关闭确认：勾选了字段才算脏，取消则保持打开。 */
async function requestCloseBulkEdit() {
  if (channelList.bulkEditDirty.value && !(await confirmDiscardChanges())) {
    return;
  }
  closeBulkEdit();
}

function handleBulkEditBeforeClose(done) {
  if (!channelList.bulkEditDirty.value) {
    closeBulkEdit();
    done();
    return;
  }
  void confirmDiscardChanges().then((discard) => {
    if (!discard) return;
    closeBulkEdit();
    done();
  });
}

async function applyBulkChannelEdit() {
  try {
    const updatedCount = await channelList.applyBulkChannelEdit(selectedChannels.value);
    selectedChannels.value = [];
    await nextTick();
    channelTableRef.value?.clearSelection();
    closeBulkEdit();
    await loadChannels();
    ElMessage.success(`已更新 ${updatedCount} 个渠道`);
  } catch (error) {
    ElMessage.error(error.message);
  }
}

// --- 单项诊断 ---

function openChannelTest(channel) {
  if (!canUseChatStreamTest(channel)) {
    ElMessage.warning("图片渠道使用 generation / edit 非流式接口，不能使用聊天流测试");
    return;
  }
  if (!channel?.id) {
    ElMessage.warning("请先保存渠道后再测试连接");
    return;
  }
  // 切换测试对象：取消上一对象的在途请求，清空旧结果。
  singleDiagnostics.reset();
  testingChannel.value = channel;
  channelTestForm.model = normalizeModels(channel.models)[0]?.model || "";
  channelTestForm.prompt = "你好";
  channelTestVisible.value = true;
}

async function testChannel() {
  const channel = testingChannel.value;
  if (!channel?.id) {
    ElMessage.warning("请先保存渠道后再测试连接");
    return;
  }
  const payload = buildChannelTestRequest(
    channel.id,
    channelTestForm.model || normalizeModels(channel.models)[0]?.model || "",
    channelTestForm.prompt || "你好",
    256
  );
  await singleDiagnostics.run(payload);
}

function closeChannelTest() {
  singleDiagnostics.cancel();
  channelTestVisible.value = false;
}

function handleChannelTestClosed() {
  // 关闭弹窗（按钮 / 点击遮罩 / ESC）时取消在途诊断请求。
  singleDiagnostics.cancel();
  channelTestVisible.value = false;
}

function channelTestModelSuggestions(query, callback) {
  callback(buildSuggestions(channelTestModelOptions.value, query));
}

// --- 批量诊断 ---

function openBulkChannelTest() {
  if (selectedChannels.value.some(isImagesChannel)) {
    ElMessage.warning("所选渠道包含图片渠道，不能使用聊天流批量测试");
    return;
  }
  if (selectedChannels.value.length === 0) {
    ElMessage.warning("请先选择渠道");
    return;
  }

  bulkDiagnostics.open(selectedChannels.value);
}

async function runBulkChannelTests() {
  await bulkDiagnostics.run();
}

function cancelBulkChannelTest() {
  bulkDiagnostics.cancel();
}

function handleBulkTestBeforeClose(done) {
  if (bulkTestRunning.value) {
    cancelBulkChannelTest();
  }
  done();
}

function closeBulkTestDialog() {
  bulkDiagnostics.close();
}

// --- 模型发现 ---

async function discoverModels() {
  const generation = discoverGuard.next();
  const signal = discoverScope.begin();
  discoverLoading.value = true;
  discoveredModels.value = [];
  selectedDiscoveredModels.value = [];
  try {
    const channel = buildChannelFromDraft(channelDraft, compatTexts, headersText.value);
    const payload = buildChannelTestPayload(channel);
    const data = await discoverChannelModels(payload, signal);
    if (!discoverGuard.isCurrent(generation)) return;
    const models = uniqueStringList(data?.models || []);
    discoveredModels.value = models;
    if (models.length === 0) {
      ElMessage.info("未发现模型");
      return;
    }

    discoverModelsVisible.value = true;
    await nextTick();
    selectDefaultDiscoveredModels();
  } catch (error) {
    if (!discoverGuard.isCurrent(generation) || isAbortError(error)) return;
    ElMessage.error(error.message);
  } finally {
    if (discoverGuard.isCurrent(generation)) {
      discoverLoading.value = false;
    }
  }
}

function addSelectedModels() {
  let addedCount = 0;
  for (const model of selectedDiscoveredModels.value) {
    if (!existingDiscoveredModelNames.value.has(model)) {
      channelDraft.models.push(defaultModelMapping(model));
      addedCount += 1;
    }
  }
  if (addedCount > 0) {
    ElMessage.success(`已添加 ${addedCount} 个模型`);
  }
  discoverModelsVisible.value = false;
  selectedDiscoveredModels.value = [];
}

function handleDiscoveredModelSelectionChange(rows) {
  selectedDiscoveredModels.value = rows.map((row) => row.model);
}

function isDiscoveredModelSelected(model) {
  return selectedDiscoveredModels.value.includes(model);
}

function setDiscoveredModelSelection(row, checked) {
  if (row.exists) {
    return;
  }

  if (checked) {
    selectedDiscoveredModels.value = uniqueStringList([...selectedDiscoveredModels.value, row.model]);
    return;
  }

  selectedDiscoveredModels.value = selectedDiscoveredModels.value.filter((model) => model !== row.model);
}

function isDiscoveredModelSelectable(row) {
  return !row.exists;
}

function selectDefaultDiscoveredModels() {
  const table = discoveredModelsTableRef.value;
  if (!table) {
    selectedDiscoveredModels.value = discoveredModelRows.value
      .filter((row) => !row.exists)
      .map((row) => row.model);
    return;
  }
  table.clearSelection();
  for (const row of discoveredModelRows.value) {
    if (!row.exists) {
      table.toggleRowSelection(row, true);
    }
  }
}

// --- 批量编辑模型映射 ---

function openBatchEdit() {
  batchEditText.value = channelDraft.models
    .filter((m) => m.model)
    .map((m) => `${m.model},${m.upstream_model || m.model}`)
    .join("\n");
  // 预填文本本身不算修改，只有相对打开时快照变化才算脏。
  batchEditSnapshot.value = batchEditText.value;
  batchEditVisible.value = true;
}

function closeBatchEdit() {
  batchEditSnapshot.value = null;
  batchEditVisible.value = false;
}

/** 模型映射批量编辑关闭确认：文本相对打开时快照变化才算脏。 */
async function requestCloseBatchEdit() {
  if (batchEditDirty.value && !(await confirmDiscardChanges())) {
    return;
  }
  closeBatchEdit();
}

function handleBatchEditBeforeClose(done) {
  if (!batchEditDirty.value) {
    closeBatchEdit();
    done();
    return;
  }
  void confirmDiscardChanges().then((discard) => {
    if (!discard) return;
    closeBatchEdit();
    done();
  });
}

function applyBatchEdit() {
  const lines = batchEditText.value.split("\n");
  const newModels = [];
  for (const line of lines) {
    const trimmed = line.trim();
    if (!trimmed) continue;

    const commaIdx = trimmed.indexOf(",");
    if (commaIdx === -1) {
      ElMessage.warning(`格式错误（缺少逗号），已跳过：${trimmed}`);
      continue;
    }

    const model = trimmed.slice(0, commaIdx).trim();
    const upstream = trimmed.slice(commaIdx + 1).trim();

    if (!model) continue;

    newModels.push({
      model,
      upstream_model: upstream || model
    });
  }

  channelDraft.models = newModels;
  closeBatchEdit();
  ElMessage.success(`已更新 ${newModels.length} 条模型映射`);
}

// --- 渠道模型定价编辑 ---

async function openChannelPricing(channel) {
  if (!channel?.id) {
    ElMessage.error("渠道 ID 不能为空");
    return;
  }

  try {
    await pricing.open(channel);
  } catch (error) {
    ElMessage.error(error.message);
  }
}

async function loadChannelPricingRows() {
  try {
    await pricing.loadRows();
  } catch (error) {
    channelPricingRows.value = [];
    ElMessage.error(error.message);
  }
}

function openChannelPricingEditor(row) {
  pricing.openEditor(row);
}

function closeChannelPricingEditor() {
  pricing.closeEditor();
}

/** 定价编辑器关闭确认：草稿/Catalog 文本相对打开时快照变化才算脏。 */
async function requestCloseChannelPricingEditor() {
  if (channelPricingEditorDirty.value && !(await confirmDiscardChanges())) {
    return;
  }
  closeChannelPricingEditor();
}

function handleChannelPricingEditorBeforeClose(done) {
  if (!channelPricingEditorDirty.value) {
    closeChannelPricingEditor();
    done();
    return;
  }
  void confirmDiscardChanges().then((discard) => {
    if (!discard) return;
    closeChannelPricingEditor();
    done();
  });
}

async function saveChannelPricing() {
  try {
    await pricing.save();
    ElMessage.success("渠道模型信息已保存");
  } catch (error) {
    ElMessage.error(error.message);
  }
}

async function restoreChannelPricing(row) {
  if (!channelPricingChannel.value?.id || !row?.override_model?.id) {
    return;
  }

  try {
    await pricing.restore(row);
    ElMessage.success("已恢复全局模型信息");
  } catch (error) {
    ElMessage.error(error.message);
  }
}

// Expose loadChannels so App can call it on init
onMounted(() => {
  void channelRuntime.startAfter(loadChannels());
});

onBeforeUnmount(() => {
  channelRuntime.stop();
  channelList.dispose();
  discoverScope.abort();
  discoverGuard.next();
});
</script>

<style scoped>
.channel-view-tabs {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.channel-view-tabs :deep(.el-tabs__content) {
  flex: 1;
  min-height: 0;
  overflow: hidden;
}

.channel-view-tabs :deep(.el-tab-pane) {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.channel-raw-table {
  flex: 1;
  min-height: 0;
  width: 100%;
}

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

.mobile-channel-list,
.model-mapping-list,
.discover-model-list,
.pricing-model-list,
.bulk-test-card-list {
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

.mobile-channel-card,
.model-mapping-card,
.pricing-model-card,
.bulk-test-card {
  min-width: 0;
  padding: 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
}

.mobile-channel-card__header,
.pricing-model-card__header,
.bulk-test-card__header {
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

.mobile-channel-card__identity strong,
.pricing-model-card__header strong,
.bulk-test-card__header strong {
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

.mobile-channel-card__details,
.pricing-model-card__rules,
.bulk-test-card__details {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px 16px;
  margin: 12px 0;
}

.mobile-channel-card__details > div,
.pricing-model-card__rules > div,
.bulk-test-card__details > div {
  min-width: 0;
}

.mobile-channel-card__details dt,
.pricing-model-card__rules dt,
.bulk-test-card__details dt {
  margin-bottom: 3px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.mobile-channel-card__details dd,
.pricing-model-card__rules dd,
.bulk-test-card__details dd {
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

.model-mapping-empty {
  padding: 24px 12px;
  color: var(--el-text-color-secondary);
  text-align: center;
}

.model-mapping-card {
  display: grid;
  gap: 12px;
}

.model-mapping-card__field {
  display: grid;
  gap: 6px;
}

.model-mapping-card__field > span {
  color: var(--el-text-color-regular);
  font-size: 13px;
  font-weight: 600;
}

.discover-model-card {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: center;
  gap: 10px;
  min-width: 0;
  min-height: 44px;
  padding: 8px 10px;
  border-bottom: 1px solid var(--el-border-color-extra-light);
}

.discover-model-card__name {
  min-width: 0;
  overflow-wrap: anywhere;
}

.pricing-model-card__header,
.bulk-test-card__header {
  justify-content: space-between;
  align-items: flex-start;
}

.pricing-model-card__info {
  margin-top: 8px;
  color: var(--el-text-color-secondary);
  font-size: 13px;
  line-height: 1.5;
  overflow-wrap: anywhere;
}

.bulk-test-card .bulk-test-output {
  max-height: 180px;
  padding: 10px;
  border-radius: 4px;
  background: var(--el-fill-color-light);
}

.bulk-edit-alert {
  margin-bottom: 14px;
}

.bulk-edit-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px 16px;
}

.bulk-edit-row {
  display: grid;
  grid-template-columns: 112px minmax(0, 1fr);
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.bulk-edit-row :deep(.el-checkbox) {
  margin-right: 0;
  min-width: 0;
}

.advanced-collapse {
  margin-top: 12px;
}

@media (max-width: 900px) {
  .channel-view-tabs,
  .channel-view-tabs :deep(.el-tabs__content),
  .channel-view-tabs :deep(.el-tab-pane),
  .channel-raw-table,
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

  .bulk-edit-grid {
    grid-template-columns: 1fr;
  }
}

@media (max-width: 767px) {
  .channels-page {
    min-width: 0;
  }

  .channels-page .toolbar {
    margin-bottom: 14px;
  }

  .channels-page .toolbar-actions {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
    width: 100%;
    padding-top: 12px;
  }

  .channel-stats {
    row-gap: 12px;
  }

  .channels-page .toolbar-actions > *,
  .channels-page .toolbar-actions > :deep(.el-button),
  .channels-page .toolbar-actions > :deep(.el-tooltip__trigger),
  .channels-page .toolbar-actions > span > :deep(.el-button) {
    width: 100%;
    margin: 0;
  }

  .channels-page :deep(.el-button) {
    min-height: 44px;
  }

  .channels-page :deep(.el-input__inner),
  .channels-page :deep(.el-textarea__inner) {
    font-size: 16px;
  }

  .channel-view-tabs :deep(.el-tabs__header) {
    margin-bottom: 12px;
  }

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

  .mobile-channel-card__header > :deep(.el-checkbox),
  .discover-model-card > :deep(.el-checkbox) {
    min-width: 44px;
    min-height: 44px;
    margin-right: 0;
    justify-content: center;
  }

  .mobile-channel-card__actions :deep(.el-button) {
    padding-right: 8px;
    padding-left: 8px;
  }

  .bulk-edit-row {
    grid-template-columns: 104px minmax(0, 1fr);
  }
}

@media (max-width: 360px) {
  .mobile-channel-card__actions {
    grid-template-columns: 1fr;
  }

  .mobile-channel-card__details,
  .pricing-model-card__rules,
  .bulk-test-card__details {
    grid-template-columns: 1fr;
  }
}

@media (max-width: 767px) {
  :global(.channel-editor-drawer) {
    width: 100% !important;
    max-width: 100vw;
  }

  :global(.channel-editor-drawer .el-drawer__header) {
    min-height: 56px;
    margin-bottom: 0;
    padding: 14px 16px;
  }

  :global(.channel-editor-drawer .el-drawer__body) {
    min-width: 0;
    padding: 12px 16px 20px;
    overflow-x: hidden;
  }

  :global(.channel-editor-drawer .el-drawer__footer) {
    padding: 10px 16px calc(10px + env(safe-area-inset-bottom));
    border-top: 1px solid var(--el-border-color-lighter);
  }

  :global(.channel-editor-drawer .el-col) {
    max-width: 100% !important;
    flex: 0 0 100% !important;
  }

  :global(.channel-mobile-dialog.is-fullscreen) {
    display: flex;
    height: 100dvh;
    max-width: 100vw;
    margin: 0;
    overflow: hidden;
    flex-direction: column;
  }

  :global(.channel-mobile-dialog .el-dialog__header) {
    flex-shrink: 0;
    min-height: 56px;
    margin-right: 0;
    padding: 16px 52px 12px 16px;
    border-bottom: 1px solid var(--el-border-color-lighter);
  }

  :global(.channel-mobile-dialog .el-dialog__title) {
    display: block;
    font-size: 16px;
    line-height: 1.4;
    overflow-wrap: anywhere;
  }

  :global(.channel-mobile-dialog .el-dialog__body) {
    flex: 1;
    min-width: 0;
    min-height: 0;
    padding: 14px 16px;
    overflow: auto;
  }

  :global(.channel-mobile-dialog .el-dialog__footer) {
    flex-shrink: 0;
    padding: 10px 16px calc(10px + env(safe-area-inset-bottom));
    border-top: 1px solid var(--el-border-color-lighter);
  }

  :global(.channel-mobile-dialog .drawer-footer),
  :global(.channel-editor-drawer .drawer-footer) {
    display: flex;
    gap: 8px;
    justify-content: flex-end;
    flex-wrap: wrap;
  }

  :global(.channel-mobile-dialog .el-button),
  :global(.channel-editor-drawer .el-button) {
    min-height: 44px;
  }

  :global(.channel-mobile-dialog .el-input__inner),
  :global(.channel-mobile-dialog .el-textarea__inner),
  :global(.channel-editor-drawer .el-input__inner),
  :global(.channel-editor-drawer .el-textarea__inner) {
    font-size: 16px;
  }

  :global(.channel-mobile-dialog .el-divider__text),
  :global(.channel-editor-drawer .el-divider__text) {
    max-width: calc(100vw - 64px);
    white-space: normal;
  }

  :global(.channel-test-dialog .el-descriptions__cell) {
    overflow-wrap: anywhere;
  }

  :global(.channel-test-dialog .channel-test-json) {
    max-width: 100%;
    overflow-x: auto;
    overflow-wrap: anywhere;
  }
}
</style>

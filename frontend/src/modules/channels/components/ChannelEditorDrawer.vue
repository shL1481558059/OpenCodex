<template>
  <el-drawer
    v-model="visible"
    :title="editingIndex === -1 ? '新增渠道' : '编辑渠道'"
    :size="isMobile ? '100%' : '720px'"
    class="channel-editor-drawer"
    :show-close="!saveLoading"
    :close-on-click-modal="!saveLoading"
    :close-on-press-escape="!saveLoading"
    :before-close="beforeClose"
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
        <el-col v-if="supportsMapDeveloperToSystem(channelDraft.type)" :span="24">
          <el-form-item>
            <template #label>
              <span class="form-label-with-tip">
                <span>将 developer 映射为 system</span>
                <el-tooltip
                  content="默认保留 developer 角色及其历史位置。仅当 Chat 上游不支持 developer 角色时开启；开启后会合并为 system 消息，可能改变提示词缓存前缀。"
                  placement="top"
                >
                  <el-icon class="form-label-tip"><Warning /></el-icon>
                </el-tooltip>
              </span>
            </template>
            <el-switch
              v-model="compatTexts.map_developer_to_system"
              active-text="开启"
              inactive-text="关闭"
            />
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
            <el-select v-model="channelDraft.type" class="full-width" @change="emit('type-change')">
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
      <el-button style="margin-top: 8px; margin-left: 8px" :loading="discoverLoading" @click="emit('discover')">
        发现模型
      </el-button>
      <el-button style="margin-top: 8px; margin-left: 8px" @click="emit('batch-edit')">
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
        <el-button :disabled="saveLoading" @click="emit('cancel')">取消</el-button>
        <el-button type="primary" :loading="saveLoading" @click="emit('save')">保存渠道</el-button>
      </div>
    </template>
  </el-drawer>
</template>

<script setup lang="ts">
import { computed } from "vue";
import type { DialogBeforeCloseFn } from "element-plus";
import { Delete, Plus, Warning } from "@element-plus/icons-vue";
import {
  supportsApplyPatchPromptCompat,
  supportsMapDeveloperToSystem,
  supportsPreserveThinkingHistory,
  type ChannelDraft,
  type CompatTexts,
} from "../state/channelDraft";
import { isImagesChannel } from "../state/channelImagesState.js";
import { defaultModelMapping } from "../state/channelValues";

const props = defineProps<{
  channelDraft: ChannelDraft;
  compatTexts: CompatTexts;
  editingIndex: number;
  isMobile: boolean;
  saveLoading: boolean;
  discoverLoading: boolean;
  beforeClose: DialogBeforeCloseFn;
}>();
const visible = defineModel<boolean>({ required: true });
const headersText = defineModel<string>("headersText", { required: true });

// 借用父页的响应式草稿编辑；快照、校验、保存和关闭仍由父页负责。
const emit = defineEmits<{
  "type-change": [];
  discover: [];
  "batch-edit": [];
  cancel: [];
  save: [];
}>();

const preserveThinkingHistoryHint = computed(() =>
  props.channelDraft.type === "chat"
    ? "开启后会把历史思考文本作为 assistant.reasoning_content 随请求回传；DeepSeek 等模型在 thinking 模式下要求回传该字段，缺失会被上游拒绝"
    : "开启后会将对端 Anthropic thinking blocks（含签名）编码到 encrypted_content 字段，并在回传时恢复，确保交错思考上下文不丢失"
);
</script>

<style scoped>
.model-mapping-list {
  display: grid;
  gap: 10px;
  min-width: 0;
}

.model-mapping-card {
  min-width: 0;
  padding: 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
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

  :global(.channel-editor-drawer .drawer-footer) {
    display: flex;
    gap: 8px;
    justify-content: flex-end;
    flex-wrap: wrap;
  }

  :global(.channel-editor-drawer .el-button) {
    min-height: 44px;
  }

  :global(.channel-editor-drawer .el-input__inner),
  :global(.channel-editor-drawer .el-textarea__inner) {
    font-size: 16px;
  }

  :global(.channel-editor-drawer .el-divider__text) {
    max-width: calc(100vw - 64px);
    white-space: normal;
  }
}
</style>

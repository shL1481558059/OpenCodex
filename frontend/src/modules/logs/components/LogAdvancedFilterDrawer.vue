<template>
  <el-drawer v-model="visible" title="更多筛选" direction="rtl" size="min(520px, 100vw)" class="log-filter-drawer">
    <el-alert v-if="dirty" class="log-filter-drawer__pending"
      title="条件修改后点击“应用筛选”才会刷新列表" type="info" :closable="false" />
    <el-form class="log-filter-advanced-form log-filter-advanced-form--drawer" label-position="top">
      <div v-if="timePreset === 'custom'" class="log-filter-section">
        <div class="log-filter-section__title">自定义时间</div>
        <el-form-item label="开始时间">
          <el-date-picker v-model="draft.created_from" type="datetime" :clearable="false" />
        </el-form-item>
        <el-form-item label="结束时间">
          <el-date-picker v-model="draft.created_to" type="datetime" :clearable="false" />
        </el-form-item>
      </div>
      <div class="log-filter-section">
        <div class="log-filter-section__title">关联链路</div>
        <template v-for="field in identifiers" :key="field.key">
          <el-form-item v-if="identifierField !== field.key" :label="field.label">
            <el-autocomplete
              v-model="draft[field.key]"
              :fetch-suggestions="(query: string, callback: SuggestionCallback) => loadSuggestions(field.key, query, callback)"
              :debounce="300" :trigger-on-focus="false" clearable
              @keyup.enter.stop.prevent="emit('apply')"
            />
          </el-form-item>
        </template>
      </div>
      <div class="log-filter-section">
        <div class="log-filter-section__title">请求属性</div>
        <el-form-item label="路径">
          <el-select v-model="draft.path" clearable filterable remote
            :remote-method="(query: string) => loadOptions('path', query)" :loading="optionLoading.path"
            @visible-change="(open: boolean) => filterVisible('path', open)">
            <el-option v-for="item in options.paths" :key="item" :label="item" :value="item" />
          </el-select>
        </el-form-item>
        <el-form-item label="日志类型">
          <el-select v-model="draft.request_type" clearable @visible-change="(open: boolean) => filterVisible('request_type', open)">
            <el-option v-for="item in options.request_types" :key="item" :label="formatRequestType(item)" :value="item" />
          </el-select>
          <div class="log-filter-help">未选择时默认不含渠道尝试日志</div>
        </el-form-item>
      </div>
      <div class="log-filter-section">
        <div class="log-filter-section__title">结果与权限</div>
        <el-form-item label="状态码">
          <el-select v-model="draft.status_code" clearable filterable remote
            :remote-method="(query: string) => loadOptions('status_code', query)" :loading="optionLoading.status_code"
            @visible-change="(open: boolean) => filterVisible('status_code', open)">
            <el-option v-for="item in options.status_codes" :key="item" :label="item" :value="String(item)" />
          </el-select>
        </el-form-item>
        <el-form-item v-if="canManage" label="用户">
          <el-select v-model="draft.owner_username" clearable filterable remote
            :remote-method="(query: string) => loadOptions('owner_username', query)" :loading="optionLoading.owner_username"
            @visible-change="(open: boolean) => filterVisible('owner_username', open)">
            <el-option v-for="item in options.owner_usernames" :key="item" :label="item" :value="item" />
          </el-select>
        </el-form-item>
        <el-form-item label="Key 名称">
          <el-select v-model="draft.api_key_id" clearable filterable remote
            :remote-method="(query: string) => loadOptions('api_key_id', query)" :loading="optionLoading.api_key_id"
            @visible-change="(open: boolean) => filterVisible('api_key_id', open)">
            <el-option v-for="item in options.api_key_ids" :key="readOptionValue(item)"
              :label="formatApiKeyOptionLabel(item)" :value="readOptionValue(item)" />
          </el-select>
        </el-form-item>
      </div>
    </el-form>
    <template #footer>
      <div class="log-filter-advanced-actions">
        <span>已选 {{ selectedCount }} 项</span>
        <el-button @click="emit('clear')">清空高级</el-button>
        <el-button type="primary" :loading="loading" @click="emit('apply')">应用筛选</el-button>
      </div>
    </template>
  </el-drawer>
</template>

<script setup lang="ts">
import type { LogFilterOptionState, SuggestionCallback, useLogFilterOptions } from "../composables/useLogFilterOptions";
import type { LogFilterState, LogQuickIdentifierField, LogTimePreset } from "../state/logFilters";
import { formatApiKeyOptionLabel, formatRequestType, readOptionValue } from "../state/logFormat";

defineProps<{
  draft: LogFilterState;
  options: LogFilterOptionState;
  optionLoading: Record<string, boolean>;
  timePreset: LogTimePreset;
  identifierField: LogQuickIdentifierField;
  canManage: boolean;
  dirty: boolean;
  loading: boolean;
  selectedCount: number;
  loadOptions: ReturnType<typeof useLogFilterOptions>["loadFilterOptions"];
  filterVisible: ReturnType<typeof useLogFilterOptions>["handleFilterVisible"];
  loadSuggestions: ReturnType<typeof useLogFilterOptions>["loadTextFilterSuggestions"];
}>();
const visible = defineModel<boolean>({ required: true });
// 日期、选项和草稿仍借用页面；这里只发出命令，成功后是否关闭由页面决定。
const emit = defineEmits<{ clear: []; apply: [] }>();
const identifiers = [
  { key: "request_id", label: "请求 ID" },
  { key: "conversation_key", label: "会话键" },
  { key: "conversation_turn_id", label: "Turn ID" },
  { key: "conversation_window_id", label: "窗口 ID" },
  { key: "previous_response_id", label: "上一响应 ID" },
] as const;
</script>

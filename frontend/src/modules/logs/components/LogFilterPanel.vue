<template>
  <div class="log-filter-shell">
    <el-form class="log-filter-form log-filter-quick" @submit.prevent="emit('submit', 1)">
      <el-form-item label="时间范围" class="log-filter-quick__range">
        <el-select v-model="timePreset" @change="emit('time-change', $event)">
          <el-option v-for="item in LOG_TIME_PRESET_OPTIONS" :key="item.value" :label="item.label" :value="item.value" />
        </el-select>
      </el-form-item>
      <el-form-item label="标识" class="log-filter-quick__identity">
        <div class="log-filter-identity-control">
          <el-select v-model="identifierField" class="log-filter-identity-control__type" @change="emit('identifier-change', $event)">
            <el-option v-for="item in LOG_IDENTIFIER_FIELD_OPTIONS" :key="item.value" :label="item.label" :value="item.value" />
          </el-select>
          <el-autocomplete
            v-model="identifierValue"
            class="log-filter-identity-control__value"
            :fetch-suggestions="identifierSuggestions"
            :debounce="300"
            :trigger-on-focus="false"
            clearable
            placeholder="输入标识值"
            @keyup.enter.stop.prevent="emit('submit', 1)"
          />
        </div>
      </el-form-item>
      <el-form-item label="状态">
        <el-select v-model="draft.request_status" clearable>
          <el-option v-for="item in options.request_statuses" :key="item" :label="formatRequestStatus(item)" :value="item" />
        </el-select>
      </el-form-item>
      <el-form-item label="模型">
        <el-autocomplete
          v-model="draft.model"
          :fetch-suggestions="modelSuggestions"
          :debounce="300"
          :trigger-on-focus="false"
          clearable
          placeholder="全部模型"
          @keyup.enter.stop.prevent="emit('submit', 1)"
        />
      </el-form-item>
      <el-form-item label="渠道">
        <el-select
          v-model="draft.channel_id"
          clearable filterable remote
          :remote-method="(query: string) => loadOptions('channel_id', query)"
          :loading="optionLoading.channel_id"
          @visible-change="(visible: boolean) => filterVisible('channel_id', visible)"
        >
          <el-option v-for="item in options.channel_ids" :key="readOptionValue(item)"
            :label="formatChannelOptionLabel(item)" :value="readOptionValue(item)" />
        </el-select>
      </el-form-item>
      <div class="log-filter-quick__actions log-filter-actions">
        <el-button type="primary" :icon="Search" native-type="submit" :loading="loading">查询</el-button>
        <el-button link @click="emit('reset')">重置</el-button>
        <el-button class="log-filter-advanced-trigger" :icon="Filter" @click="emit('advanced')">
          更多筛选
          <el-tag v-if="appliedAdvancedCount" size="small" effect="plain">{{ appliedAdvancedCount }}</el-tag>
        </el-button>
      </div>
    </el-form>
    <div v-if="chips.length || dirty" class="log-active-filters" aria-live="polite">
      <span v-if="chips.length" class="log-active-filters__label">已应用</span>
      <div v-if="chips.length" class="log-active-filters__list">
        <el-tag v-for="chip in chips" :key="chip.key" closable effect="plain" @close="emit('clear-chip', chip.key)">
          {{ chip.label }}
        </el-tag>
      </div>
      <span v-if="dirty" class="log-active-filters__pending">有未应用更改</span>
    </div>
  </div>
</template>

<script setup lang="ts">
import { Filter, Search } from "@element-plus/icons-vue";
import type { SuggestionCallback, useLogFilterOptions, LogFilterOptionState } from "../composables/useLogFilterOptions";
import {
  LOG_IDENTIFIER_FIELD_OPTIONS, LOG_TIME_PRESET_OPTIONS,
  type LogFilterState, type LogQuickIdentifierField, type LogTimePreset,
} from "../state/logFilters";
import { formatChannelOptionLabel, formatRequestStatus, readOptionValue } from "../state/logFormat";

defineProps<{
  draft: LogFilterState;
  options: LogFilterOptionState;
  optionLoading: Record<string, boolean>;
  loading: boolean;
  dirty: boolean;
  chips: readonly { key: string; label: string }[];
  appliedAdvancedCount: number;
  identifierSuggestions: (query: string, callback: SuggestionCallback) => void | Promise<void>;
  modelSuggestions: (query: string, callback: SuggestionCallback) => void | Promise<void>;
  loadOptions: ReturnType<typeof useLogFilterOptions>["loadFilterOptions"];
  filterVisible: ReturnType<typeof useLogFilterOptions>["handleFilterVisible"];
}>();
const timePreset = defineModel<LogTimePreset>("timePreset", { required: true });
const identifierField = defineModel<LogQuickIdentifierField>("identifierField", { required: true });
const identifierValue = defineModel<string>("identifierValue", { required: true });
// 只绑定页面的唯一草稿；提交、错误提示与已应用快照仍归页面状态。
const emit = defineEmits<{
  submit: [page: number];
  reset: [];
  advanced: [];
  "time-change": [value: LogTimePreset];
  "identifier-change": [value: LogQuickIdentifierField];
  "clear-chip": [key: string];
}>();
</script>

<template>
  <el-dialog
    v-model="visible"
    :title="title"
    width="640px"
    :fullscreen="isMobile"
    class="channel-mobile-dialog channel-test-dialog"
    @closed="emit('closed')"
  >
    <el-descriptions v-if="testingChannel" :column="isMobile ? 1 : 2" border class="channel-test-summary">
      <el-descriptions-item label="渠道">{{ testingChannel.name || testingChannel.id }}</el-descriptions-item>
      <el-descriptions-item label="服务类型">{{ testingChannel.type }}</el-descriptions-item>
      <el-descriptions-item label="ID">{{ testingChannel.id }}</el-descriptions-item>
      <el-descriptions-item label="状态">
        {{ testingChannel.enabled === false ? "停用" : "启用" }}
      </el-descriptions-item>
    </el-descriptions>

    <el-form label-position="top" :model="form" class="channel-test-form">
      <el-form-item label="模型">
        <el-autocomplete
          :model-value="form.model"
          @update:model-value="emit('model-change', $event)"
          :fetch-suggestions="channelTestModelSuggestions"
          clearable
          class="full-width"
          placeholder="选择或输入模型"
        />
      </el-form-item>
      <el-form-item label="提示词">
        <el-input
          :model-value="form.prompt"
          @update:model-value="emit('prompt-change', $event)"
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
        <el-button @click="emit('close')">关闭</el-button>
        <el-button type="primary" :loading="testLoading" @click="emit('test')">测试连接</el-button>
      </div>
    </template>
  </el-dialog>
</template>

<script setup lang="ts">
import type { AutocompleteFetchSuggestions } from "element-plus";
import type { Channel } from "../api/channels";
import {
  formatChannelTestResult,
  getChannelTestAlertTitle,
  getChannelTestAlertType,
} from "../state/channelTestState.js";
import {
  channelTestSummaryDetails,
  formatChannelTestJson,
  hasChannelTestDetails,
  type ChannelTestResult,
} from "../state/channelDiagnostics";
import { buildSuggestions, displayMs } from "../state/channelValues";

const props = defineProps<{
  title: string;
  isMobile: boolean;
  testingChannel: Channel | null;
  form: { model: string; prompt: string };
  modelOptions: string[];
  testResult: ChannelTestResult | null;
  testLoading: boolean;
}>();
const visible = defineModel<boolean>({ required: true });

// 只呈现诊断事实和用户动作，请求取消及关闭时序仍由父页负责。
const emit = defineEmits<{
  "model-change": [model: string];
  "prompt-change": [prompt: string];
  test: [];
  close: [];
  closed: [];
}>();

const channelTestModelSuggestions: AutocompleteFetchSuggestions = (query, callback) => {
  callback(buildSuggestions(props.modelOptions, query));
};
</script>

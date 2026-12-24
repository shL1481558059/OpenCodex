<template>
  <div class="section-scroll system-settings-page">
    <div class="toolbar">
      <div>
        <h2>系统设置</h2>
        <div class="text-muted">按业务管理服务、代理策略与图片识别能力</div>
      </div>
    </div>

    <el-tabs v-model="activeSettingsTab" class="settings-tabs">
      <el-tab-pane label="图片识别" name="vision">
        <div class="settings-tab-panel">
          <div class="settings-tab-header">
            <div>
              <h3>{{ session.isSuperadmin ? "图片识别转移模型" : "我的图片识别转移模型" }}</h3>
              <div class="text-muted">
                纯文本模型收到图片时，先用这里配置的视觉模型把图片转成文字，再把纯文本请求发给原模型
              </div>
            </div>
            <div class="settings-tab-actions">
              <el-button :icon="Refresh" :loading="visionLoading" @click="loadVisionTransfer">刷新</el-button>
            </div>
          </div>

          <el-form v-loading="visionLoading" class="settings-form" label-position="top">
            <el-form-item v-if="session.isSuperadmin" label="所属用户">
              <el-select v-model="visionOwner" filterable class="settings-select" @change="loadVisionTransfer">
                <el-option v-for="item in ownerOptions" :key="item.value" :label="item.label" :value="item.value" />
              </el-select>
              <div class="text-muted">这里选的是访问密钥的所属用户，不是当前登录账号</div>
            </el-form-item>

            <el-alert
              v-if="!visionHasCandidates"
              class="settings-alert"
              type="warning"
              :title="candidateEmptyHint"
              show-icon
              :closable="false"
            />

            <el-form-item label="主视觉渠道">
              <el-select
                v-model="visionDraft.primary.channelId"
                class="settings-select"
                clearable
                placeholder="选择渠道"
                @change="(value) => onChannelChange('primary', value)"
              >
                <el-option
                  v-for="item in visionChannelOptions"
                  :key="item.value"
                  :label="`${item.label}（${item.channelType}）`"
                  :value="item.value"
                />
              </el-select>
            </el-form-item>

            <el-form-item label="主视觉模型">
              <el-select v-model="visionDraft.primary.model" class="settings-select" clearable placeholder="选择模型">
                <el-option
                  v-for="item in primaryModelOptions"
                  :key="item.value"
                  :label="item.label"
                  :value="item.value"
                />
              </el-select>
            </el-form-item>

            <el-form-item label="兜底视觉渠道">
              <el-select
                v-model="visionDraft.fallback.channelId"
                class="settings-select"
                clearable
                placeholder="可留空"
                @change="(value) => onChannelChange('fallback', value)"
              >
                <el-option
                  v-for="item in visionChannelOptions"
                  :key="item.value"
                  :label="`${item.label}（${item.channelType}）`"
                  :value="item.value"
                />
              </el-select>
            </el-form-item>

            <el-form-item label="兜底视觉模型">
              <el-select v-model="visionDraft.fallback.model" class="settings-select" clearable placeholder="可留空">
                <el-option
                  v-for="item in fallbackModelOptions"
                  :key="item.value"
                  :label="item.label"
                  :value="item.value"
                />
              </el-select>
            </el-form-item>

            <el-alert
              v-if="!fallbackEmpty && !hasModelCapability(visionState, visionDraft.fallback)"
              class="settings-alert"
              type="info"
              :title="fallbackHint"
              show-icon
              :closable="false"
            />

            <div v-if="visionState.configured" class="settings-meta">
              <el-descriptions :column="1" border>
                <el-descriptions-item label="当前生效的主">
                  <el-tag :type="primaryStatus.type">{{ primaryStatus.text }}</el-tag>
                </el-descriptions-item>
                <el-descriptions-item label="当前生效的兜底">
                  <el-tag :type="fallbackStatus.type">{{ fallbackStatus.text }}</el-tag>
                </el-descriptions-item>
              </el-descriptions>
            </div>

            <el-alert
              v-if="visionValidation"
              class="settings-alert"
              type="warning"
              :title="visionValidation"
              show-icon
              :closable="false"
            />

            <div class="settings-actions">
              <el-button
                type="primary"
                :icon="Check"
                :loading="visionSaving"
                :disabled="!visionCanSave"
                @click="saveVisionTransfer"
              >
                保存
              </el-button>
              <el-button
                v-if="visionState.configured"
                :icon="Delete"
                :loading="visionDeleting"
                @click="deleteVisionTransfer"
              >
                清除配置
              </el-button>
            </div>
          </el-form>
        </div>
      </el-tab-pane>

      <el-tab-pane v-if="session.isSuperadmin" label="服务配置" name="service">
        <div class="settings-tab-panel">
          <div class="settings-tab-header">
            <div>
              <h3>服务配置</h3>
              <div class="text-muted">配置本机服务的访问范围和监听端口，保存后可能需要重启服务生效</div>
            </div>
            <div class="settings-tab-actions">
              <el-button :icon="Refresh" :loading="loading" @click="loadSettings">刷新</el-button>
            </div>
          </div>

          <el-form v-loading="loading" class="settings-form" label-position="top">
            <el-form-item v-if="tauriRuntime" label="访问范围">
              <el-segmented v-model="draft.access_mode" :options="accessModeOptions" />
            </el-form-item>

            <el-alert
              v-if="tauriRuntime && draft.access_mode === 'lan'"
              class="settings-alert"
              type="warning"
              title="局域网访问会允许同一网络内的设备连接当前服务"
              show-icon
              :closable="false"
            />

            <el-form-item v-if="tauriRuntime" label="后端端口">
              <el-input-number
                v-model="draft.port"
                :min="1024"
                :max="65535"
                :step="1"
                controls-position="right"
              />
            </el-form-item>

            <div v-if="settings" class="settings-meta">
              <el-descriptions :column="1" border>
                <el-descriptions-item v-if="tauriRuntime" label="监听地址">{{ bindHostLabel }}</el-descriptions-item>
                <el-descriptions-item label="管理台地址">
                  <code>{{ settings.admin_url }}</code>
                </el-descriptions-item>
                <el-descriptions-item label="桌面托管">
                  <el-tag :type="settings.managed_by_desktop ? 'success' : 'info'">
                    {{ settings.managed_by_desktop ? "是" : "否" }}
                  </el-tag>
                </el-descriptions-item>
              </el-descriptions>
            </div>

            <div class="settings-actions">
              <el-button type="primary" :icon="Check" :loading="saving" @click="saveSettings">保存</el-button>
              <el-button
                v-if="restartRequired && tauriRuntime"
                type="warning"
                :icon="RefreshRight"
                :loading="restarting"
                @click="restartService"
              >
                立即重启服务
              </el-button>
            </div>

            <el-alert
              v-if="restartRequired"
              class="settings-alert"
              type="info"
              title="配置已保存，重启后端服务后生效"
              show-icon
              :closable="false"
            />
          </el-form>
        </div>
      </el-tab-pane>

      <el-tab-pane v-if="session.isSuperadmin" label="汇率设置" name="currency-rate">
        <div class="settings-tab-panel">
          <div class="settings-tab-header">
            <div>
              <h3>汇率设置</h3>
              <div class="text-muted">配置美元成本折算成人民币时使用的汇率，保存后立即生效</div>
            </div>
            <div class="settings-tab-actions">
              <el-button :icon="Refresh" :loading="proxyLoading" @click="loadProxySettings">刷新</el-button>
            </div>
          </div>

          <el-form v-loading="proxyLoading" class="settings-form" label-position="top">
            <el-form-item label="USD → CNY 汇率">
              <div class="settings-switch-row">
                <el-input-number
                  v-model="proxyDraft.usd_cny_rate"
                  :min="0.1"
                  :max="100"
                  :step="0.01"
                  :precision="4"
                  controls-position="right"
                  class="full-width"
                />
              </div>
              <div class="text-muted">用于把美元成本折算成人民币展示，默认 7.25</div>
            </el-form-item>

            <div class="settings-actions">
              <el-button
                type="primary"
                :icon="Check"
                :loading="proxySaving"
                @click="saveUsdCnyRate"
              >
                保存
              </el-button>
            </div>
          </el-form>
        </div>
      </el-tab-pane>

      <el-tab-pane v-if="session.isSuperadmin" label="代理策略" name="proxy">
        <div class="settings-tab-panel">
          <div class="settings-tab-header">
            <div>
              <h3>代理策略</h3>
              <div class="text-muted">控制代理是否拦截探测请求，配置保存后立即生效</div>
            </div>
            <div class="settings-tab-actions">
              <el-button :icon="Refresh" :loading="proxyLoading" @click="loadProxySettings">刷新</el-button>
            </div>
          </div>

          <el-form v-loading="proxyLoading" class="settings-form" label-position="top">
            <el-form-item label="拦截探测请求">
              <div class="settings-switch-row">
                <el-switch
                  v-model="proxyDraft.intercept_probe_requests"
                  active-text="开启"
                  inactive-text="关闭"
                />
              </div>
              <div class="text-muted">开启后，代理会对符合探测特征的请求进行拦截处理</div>
            </el-form-item>

            <div class="settings-actions">
              <el-button
                type="primary"
                :icon="Check"
                :loading="proxySaving"
                @click="saveProxySettings"
              >
                保存
              </el-button>
            </div>
          </el-form>
        </div>
      </el-tab-pane>

      <el-tab-pane v-if="session.isSuperadmin" label="服务状态" name="service-status">
        <section class="settings-tab-panel service-status-panel" aria-labelledby="service-status-title">
          <div class="service-status-heading">
            <div>
              <h3 id="service-status-title">宿主机资源</h3>
              <div class="text-muted">主机内存与高占用进程</div>
            </div>
            <el-tag class="service-status-stream-tag" size="small" :type="serviceStatusStatusType" effect="plain">
              {{ serviceStatusStatusLabel }}
            </el-tag>
          </div>

          <div class="service-status-summary">
            <section class="service-status-metric service-status-memory" aria-label="主机内存占用">
              <div class="service-status-metric-label">
                <span>内存占用</span>
                <span class="service-status-percent">{{ hostMemoryPercentLabel }}</span>
              </div>
              <div class="service-status-memory-value">
                <strong>{{ hostMemoryUsedLabel }}</strong>
                <span><span class="service-status-value-divider">/</span> {{ hostMemoryTotalLabel }}</span>
              </div>
              <div
                class="service-status-memory-track"
                role="progressbar"
                :aria-valuenow="hostMemoryPercent ?? 0"
                aria-valuemin="0"
                aria-valuemax="100"
                aria-label="内存占用百分比"
              >
                <span :style="{ width: `${hostMemoryProgressWidth}%` }" />
              </div>
            </section>

            <section class="service-status-metric service-status-frequency" aria-label="CPU 频率">
              <div class="service-status-metric-label">CPU 平均当前频率</div>
              <div class="service-status-frequency-value">
                <strong>{{ cpuFrequencyValue }}</strong>
                <span v-if="cpuFrequencyAvailable">GHz</span>
              </div>
              <div class="service-status-frequency-caption">{{ cpuFrequencyCaption }}</div>
            </section>
          </div>

          <div class="service-process-section">
            <div class="service-process-heading">
              <h4>内存占用最高的进程</h4>
              <span>TOP 5</span>
            </div>

            <div class="service-process-list" role="table" aria-label="宿主机内存占用最高的五个进程">
              <div class="service-process-list-header" role="row">
                <span role="columnheader">进程</span>
                <span role="columnheader">常驻内存</span>
              </div>
              <div
                v-for="(process, index) in serviceStatusProcesses"
                :key="process.pid"
                class="service-process-row"
                role="row"
              >
                <div class="service-process-identity" role="cell">
                  <span class="service-process-rank">{{ String(index + 1).padStart(2, "0") }}</span>
                  <span class="service-process-name-group">
                    <strong class="service-process-name">{{ process.name }}</strong>
                    <span class="service-process-pid">PID {{ process.pid }}</span>
                  </span>
                </div>
                <div class="service-process-memory" role="cell">
                  <span class="service-process-memory-value">{{ formatBytes(process.rssBytes) }}</span>
                  <span class="service-process-memory-track" aria-hidden="true">
                    <span :style="{ width: `${process.shareOfTopProcessPercent}%` }" />
                  </span>
                </div>
              </div>
              <div v-if="!serviceStatusProcesses.length" class="service-process-empty">
                {{ serviceStatusStreamStatus === "connecting" ? "正在读取宿主机指标…" : "暂无可用的宿主机进程数据" }}
              </div>
            </div>
          </div>
        </section>
      </el-tab-pane>

    </el-tabs>
  </div>
</template>

<script setup>
import { computed, onMounted, onUnmounted, ref, watch } from "vue";
import { Check, Delete, Refresh, RefreshRight } from "@element-plus/icons-vue";
import { useSessionStore } from "@/modules/auth/stores/session";
import { useUnsavedChanges } from "@/shared/composables/useUnsavedChanges";
import { hasModelCapability } from "../state/visionTransferState";
import { useVisionTransferSettings } from "../composables/useVisionTransferSettings";
import { useProxySettings } from "../composables/useProxySettings";
import { useServiceSettings } from "../composables/useServiceSettings";
import {
  createHostSystemMetricsStream,
} from "../api/systemSettings";

// 过渡期保留 props 声明（集成阶段由 lead 统一移除）；页面不再读取 api/isSuperadmin。
const session = useSessionStore();
const sessionIsSuperadmin = computed(() => session.isSuperadmin);

const activeSettingsTab = ref("vision");
const serviceStatusMetrics = ref(null);
const serviceStatusStreamStatus = ref("idle");

function formatBytes(bytes, precision = 1) {
  if (typeof bytes !== "number" || !Number.isFinite(bytes) || bytes < 0) return "—";
  if (bytes < 1024) return `${Math.round(bytes)} B`;
  const units = ["KB", "MB", "GB", "TB"];
  let value = bytes;
  let unitIndex = -1;
  do {
    value /= 1024;
    unitIndex += 1;
  } while (value >= 1024 && unitIndex < units.length - 1);
  return `${value.toFixed(unitIndex >= 2 ? precision : 0)} ${units[unitIndex]}`;
}

const hostMemoryPercent = computed(() => serviceStatusMetrics.value?.memory?.usagePercent ?? null);
const hostMemoryPercentLabel = computed(() =>
  hostMemoryPercent.value === null ? "—" : `${hostMemoryPercent.value}%`,
);
const hostMemoryProgressWidth = computed(() => Math.max(0, Math.min(100, hostMemoryPercent.value ?? 0)));
const hostMemoryUsedLabel = computed(() => formatBytes(serviceStatusMetrics.value?.memory?.usedBytes));
const hostMemoryTotalLabel = computed(() => formatBytes(serviceStatusMetrics.value?.memory?.totalBytes, 0));
const cpuFrequencyAvailable = computed(
  () => typeof serviceStatusMetrics.value?.cpu?.currentFrequencyHz === "number",
);
const cpuFrequencyValue = computed(() => {
  const hertz = serviceStatusMetrics.value?.cpu?.currentFrequencyHz;
  return typeof hertz === "number" && Number.isFinite(hertz) ? (hertz / 1_000_000_000).toFixed(2) : "—";
});
const cpuFrequencyCaption = computed(() =>
  cpuFrequencyAvailable.value ? "全核实时频率均值" : "当前主机未提供实时频率",
);
const serviceStatusProcesses = computed(() => serviceStatusMetrics.value?.processes ?? []);
const serviceStatusStatusLabel = computed(() => {
  if (serviceStatusStreamStatus.value === "live") {
    return serviceStatusMetrics.value?.scope === "host" ? "宿主机 · 实时" : "当前环境 · 实时";
  }
  if (serviceStatusStreamStatus.value === "connecting") return "连接中";
  if (serviceStatusStreamStatus.value === "disconnected") return "连接中断";
  return "未连接";
});
const serviceStatusStatusType = computed(() =>
  serviceStatusStreamStatus.value === "live"
    ? "success"
    : serviceStatusStreamStatus.value === "disconnected"
      ? "danger"
      : "info",
);
const serviceStatusStream = createHostSystemMetricsStream({
  onMetrics: (payload) => {
    serviceStatusMetrics.value = payload;
  },
  onStatus: (status) => {
    serviceStatusStreamStatus.value = status;
  },
});

// 视觉转移
const {
  loading: visionLoading,
  saving: visionSaving,
  deleting: visionDeleting,
  owner: visionOwner,
  ownerOptions,
  state: visionState,
  draft: visionDraft,
  dirty: visionDirty,
  channelOptions: visionChannelOptions,
  primaryModelOptions,
  fallbackModelOptions,
  hasCandidates: visionHasCandidates,
  validation: visionValidation,
  canSave: visionCanSave,
  primaryStatus,
  fallbackStatus,
  fallbackEmpty,
  fallbackHint,
  candidateEmptyHint,
  onChannelChange,
  loadOwnerOptions,
  load: loadVisionTransfer,
  save: saveVisionTransfer,
  remove: deleteVisionTransfer
} = useVisionTransferSettings(() => sessionIsSuperadmin.value);

// 服务配置
const {
  loading,
  saving,
  restarting,
  restartRequired,
  committed: settings,
  draft,
  dirty: serviceDirty,
  tauriRuntime,
  accessModeOptions,
  hostLabel: bindHostLabel,
  load: loadSettings,
  save: saveSettings,
  restart: restartService
} = useServiceSettings();

// 代理策略 + 汇率
const {
  loading: proxyLoading,
  saving: proxySaving,
  draft: proxyDraft,
  dirty: proxyDirty,
  load: loadProxySettings,
  save: saveProxySettings,
  saveUsdCnyRate
} = useProxySettings();

// 路由离开保护：三个 tab 中任一存在未保存修改时统一拦截。
const hasUnsavedChanges = computed(
  () => serviceDirty.value || proxyDirty.value || visionDirty.value,
);
useUnsavedChanges({ isDirty: () => hasUnsavedChanges.value });

watch(
  activeSettingsTab,
  (tab) => {
    if (tab === "service-status" && sessionIsSuperadmin.value) {
      serviceStatusStream.start();
    } else {
      serviceStatusStream.stop();
    }
  },
  { immediate: true },
);

onUnmounted(() => {
  serviceStatusStream.stop();
});

onMounted(async () => {
  // 全局项仍然只有 superadmin 能读,普通 user 不发这个请求,避免一进页面就弹 403。
  if (sessionIsSuperadmin.value) {
    await Promise.all([loadSettings(), loadProxySettings(), loadOwnerOptions()]);
  }

  await loadVisionTransfer();
});
</script>

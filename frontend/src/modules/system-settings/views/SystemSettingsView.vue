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

    </el-tabs>
  </div>
</template>

<script setup>
import { computed, onMounted, ref } from "vue";
import { Check, Delete, Refresh, RefreshRight } from "@element-plus/icons-vue";
import { useSessionStore } from "@/modules/auth/stores/session";
import { useUnsavedChanges } from "@/shared/composables/useUnsavedChanges";
import { hasModelCapability } from "../state/visionTransferState";
import { useVisionTransferSettings } from "../composables/useVisionTransferSettings";
import { useProxySettings } from "../composables/useProxySettings";
import { useServiceSettings } from "../composables/useServiceSettings";

// 过渡期保留 props 声明（集成阶段由 lead 统一移除）；页面不再读取 api/isSuperadmin。
const session = useSessionStore();
const sessionIsSuperadmin = computed(() => session.isSuperadmin);

const activeSettingsTab = ref("vision");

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

onMounted(async () => {
  // 全局项仍然只有 superadmin 能读,普通 user 不发这个请求,避免一进页面就弹 403。
  if (sessionIsSuperadmin.value) {
    await Promise.all([loadSettings(), loadProxySettings(), loadOwnerOptions()]);
  }

  await loadVisionTransfer();
});
</script>
<template>
  <div class="login-wrap">
    <el-card class="login-card setup-card" shadow="never">
      <template #header>
        <div class="setup-header">
          <div class="header-brand-logo setup-logo">O</div>
          <div class="setup-title">OpenCodex 初始化</div>
          <div class="text-muted">创建超级管理员并设置本机服务</div>
        </div>
      </template>

      <el-form label-position="top" @submit.prevent="handleSetup">
        <el-form-item label="用户名">
          <el-input v-model="username" autocomplete="username" @keyup.enter="handleSetup" />
        </el-form-item>

        <el-form-item label="密码">
          <el-input
            v-model="password"
            type="password"
            show-password
            autocomplete="new-password"
            @keyup.enter="handleSetup"
          />
        </el-form-item>

        <el-form-item label="访问范围">
          <el-segmented v-model="accessMode" :options="accessModeOptions" class="full-width" />
        </el-form-item>

        <el-alert
          v-if="accessMode === 'lan'"
          class="setup-alert"
          type="warning"
          title="局域网访问会允许同一网络内的设备连接当前服务"
          show-icon
          :closable="false"
        />

        <el-form-item label="后端端口">
          <el-input-number
            v-model="port"
            class="full-width"
            :min="1024"
            :max="65535"
            :step="1"
            controls-position="right"
          />
        </el-form-item>

        <el-button type="primary" class="full-width" :loading="loading" @click="handleSetup">
          完成初始化
        </el-button>
      </el-form>
    </el-card>
  </div>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import { useRouter } from "vue-router";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { isTauriRuntime, restartBackend } from "@/shared/platform/tauriBackend";
import { useSessionStore } from "../stores/session";
import type { SetupCompleteResponse } from "../types";

const router = useRouter();
const session = useSessionStore();

const accessModeOptions = [
  { label: "仅本地访问", value: "localhost" },
  { label: "局域网访问", value: "lan" },
];

const username = ref("admin");
const password = ref("");
const accessMode = ref(String(session.setupSettings?.access_mode ?? "localhost"));
const port = ref(Number(session.setupSettings?.port ?? 18080));
const loading = ref(false);

const canSubmit = computed(() => !loading.value);

function reportModelCatalogSync(data: SetupCompleteResponse): void {
  const sync = data.model_catalog_sync;
  if (sync?.status === "failed") {
    ElMessage.warning("初始化已完成，但模型目录同步失败，请稍后在模型信息页重试");
    return;
  }
  if (sync?.status === "completed") {
    const created = sync.result?.models?.created ?? 0;
    ElMessage.success(`初始化完成，已同步 ${created} 个模型`);
    return;
  }
  ElMessage.success("初始化完成");
}

async function handleSetup(): Promise<void> {
  if (!canSubmit.value) return;
  loading.value = true;
  try {
    const data = await session.completeSetup({
      username: username.value,
      password: password.value,
      system_settings: {
        access_mode: accessMode.value,
        port: Number(port.value),
      },
    });
    password.value = "";
    reportModelCatalogSync(data);

    const settings = data.system_settings;
    if (settings?.restart_required && isTauriRuntime()) {
      const restartResult = await restartBackend();
      window.location.href = restartResult?.admin_url || settings.admin_url || "/admin/";
      return;
    }

    await router.replace({ name: "dashboard" });
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : "初始化失败");
  } finally {
    loading.value = false;
  }
}
</script>

<style scoped>
.setup-header {
  text-align: center;
  padding: 6px 0;
}

.setup-logo {
  margin: 0 auto 12px;
  width: 36px;
  height: 36px;
  font-size: 18px;
  border-radius: 9px;
}

.setup-title {
  font-size: 18px;
  font-weight: 700;
  color: var(--el-text-color-primary);
}
</style>

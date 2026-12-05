<template>
  <div class="login-wrap">
    <el-card class="login-card" shadow="never">
      <template #header>
        <strong>初始化失败</strong>
      </template>
      <el-alert type="error" :title="session.initError ?? '未知错误'" show-icon :closable="false" />
      <el-button type="primary" class="full-width retry-button" :loading="retrying" @click="handleRetry">
        重试
      </el-button>
    </el-card>
  </div>
</template>

<script setup lang="ts">
import { ref } from "vue";
import { useRouter } from "vue-router";
import { useSessionStore } from "@/modules/auth/stores/session";

const session = useSessionStore();
const router = useRouter();
const retrying = ref(false);

async function handleRetry(): Promise<void> {
  retrying.value = true;
  try {
    await session.init(true);
    if (session.initError) return;
    if (session.needsSetup) {
      await router.replace({ name: "setup" });
    } else if (session.authenticated) {
      await router.replace({ name: "dashboard" });
    } else {
      await router.replace({ name: "login" });
    }
  } finally {
    retrying.value = false;
  }
}
</script>

<style scoped>
.retry-button {
  margin-top: 16px;
}
</style>

<template>
  <div class="login-wrap">
    <el-card class="login-card" shadow="never">
      <template #header>
        <div class="login-header">
          <div class="header-brand-logo login-logo">O</div>
          <div class="login-title">OpenCodex 管理台</div>
          <div class="text-muted">请输入用户名和密码</div>
        </div>
      </template>
      <el-form label-position="top" @submit.prevent="handleLogin">
        <el-form-item label="用户名">
          <el-input v-model="username" autocomplete="username" @keyup.enter="handleLogin" />
        </el-form-item>
        <el-form-item label="密码">
          <el-input
            v-model="password"
            type="password"
            show-password
            autocomplete="current-password"
            @keyup.enter="handleLogin"
          />
        </el-form-item>
        <el-button type="primary" class="full-width" :loading="loading" @click="handleLogin">
          登录
        </el-button>
      </el-form>
    </el-card>
  </div>
</template>

<script setup lang="ts">
import { ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import { useSessionStore } from "../stores/session";
import { normalizeInternalPath } from "@/app/router/url";

const route = useRoute();
const router = useRouter();
const session = useSessionStore();

const username = ref("");
const password = ref("");
const loading = ref(false);

async function handleLogin(): Promise<void> {
  if (loading.value) return;
  loading.value = true;
  try {
    await session.login(username.value, password.value);
    password.value = "";
    const redirect = normalizeInternalPath(route.query.redirect);
    await router.replace(redirect ?? { name: "dashboard" });
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : "登录失败");
  } finally {
    loading.value = false;
  }
}
</script>

<style scoped>
.login-header {
  text-align: center;
  padding: 6px 0;
}

.login-logo {
  margin: 0 auto 12px;
  width: 36px;
  height: 36px;
  font-size: 18px;
  border-radius: 9px;
}

.login-title {
  font-size: 18px;
  font-weight: 700;
  color: var(--el-text-color-primary);
}
</style>

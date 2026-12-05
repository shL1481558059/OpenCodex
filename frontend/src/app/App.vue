<template>
  <el-config-provider :locale="zhCn">
    <div v-if="!session.initialized" class="login-wrap">
      <el-empty description="正在加载管理台" />
    </div>
    <RouterView v-else />
  </el-config-provider>
</template>

<script setup lang="ts">
import zhCn from "element-plus/es/locale/lang/zh-cn";
import { useSessionStore } from "@/modules/auth/stores/session";

// 启动初始化由首个路由守卫触发；此处在守卫完成前显示统一的加载态，
// 初始化失败则跳转 /init-error 由独立路由展示错误与重试。
const session = useSessionStore();
</script>

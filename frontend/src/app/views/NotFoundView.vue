<template>
  <div class="login-wrap">
    <el-card class="login-card" shadow="never">
      <el-empty description="页面不存在">
        <el-button type="primary" @click="goHome">返回仪表盘</el-button>
      </el-empty>
    </el-card>
  </div>
</template>

<script setup lang="ts">
import { useRouter } from "vue-router";

const router = useRouter();

function goHome(): void {
  void router.replace({ name: "dashboard" });
}
</script>

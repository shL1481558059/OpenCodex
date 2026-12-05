<template>
  <div class="app-page">
    <el-container class="app-shell">
      <el-header class="app-header">
        <div class="header-brand">
          <button class="mobile-menu-button" type="button" aria-label="打开菜单" title="打开菜单" @click="mobileMenuVisible = true">
            <el-icon><Expand /></el-icon>
          </button>
          <div class="header-brand-logo">O</div>
          <span class="header-brand-title">OpenCodex Proxy</span>
        </div>
        <div class="header-actions">
          <div v-if="session.user" class="current-user">
            <span>{{ session.user.username }}</span>
            <el-tag size="small" :type="session.isSuperadmin ? 'success' : 'info'">
              {{ session.isSuperadmin ? "超级管理员" : "普通用户" }}
            </el-tag>
          </div>
          <el-dropdown trigger="click" @command="handleThemeCommand">
            <el-button class="theme-toggle-btn" size="default">
              <el-icon>
                <Sunny v-if="theme.setting === 'light'" />
                <Moon v-else-if="theme.setting === 'dark'" />
                <Monitor v-else />
              </el-icon>
              <span class="theme-label-text">{{ theme.label }}</span>
            </el-button>
            <template #dropdown>
              <el-dropdown-menu>
                <el-dropdown-item command="light">
                  <span class="theme-option">
                    <span>浅色模式</span>
                    <el-icon v-if="theme.setting === 'light'"><Check /></el-icon>
                  </span>
                </el-dropdown-item>
                <el-dropdown-item command="dark">
                  <span class="theme-option">
                    <span>深色模式</span>
                    <el-icon v-if="theme.setting === 'dark'"><Check /></el-icon>
                  </span>
                </el-dropdown-item>
                <el-dropdown-item command="system">
                  <span class="theme-option">
                    <span>跟随系统</span>
                    <el-icon v-if="theme.setting === 'system'"><Check /></el-icon>
                  </span>
                </el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>
          <el-popconfirm
            title="确认退出当前账号登录？"
            confirm-button-text="退出登录"
            cancel-button-text="取消"
            confirm-button-type="danger"
            @confirm="handleLogout"
          >
            <template #reference>
              <el-button class="logout-btn" :icon="SwitchButton" size="default">
                <span class="logout-text">退出</span>
              </el-button>
            </template>
          </el-popconfirm>
        </div>
      </el-header>

      <el-container class="app-body">
        <el-aside :width="menuCollapsed ? '72px' : '260px'" class="app-aside" :class="{ 'app-aside--collapsed': menuCollapsed }">
          <el-menu class="side-menu" :collapse="menuCollapsed" :default-active="activeMenuPath" @select="handleMenuSelect">
            <el-menu-item v-for="item in menuItems" :key="item.index" :index="item.index">
              <el-icon><component :is="item.icon" /></el-icon>
              <span>{{ item.label }}</span>
            </el-menu-item>
          </el-menu>
          <button
            class="menu-collapse-button"
            type="button"
            :aria-label="menuCollapsed ? '展开菜单' : '收起菜单'"
            :title="menuCollapsed ? '展开菜单' : '收起菜单'"
            @click="menuCollapsed = !menuCollapsed"
          >
            <el-icon>
              <DArrowRight v-if="menuCollapsed" />
              <DArrowLeft v-else />
            </el-icon>
            <span v-if="!menuCollapsed">收起</span>
          </button>
        </el-aside>

        <el-main class="main-content">
          <div class="content-panel">
            <section>
              <div v-if="route.meta.scroll" class="section-scroll">
                <RouterView />
              </div>
              <RouterView v-else />
            </section>
          </div>
        </el-main>
      </el-container>
    </el-container>

    <el-drawer v-model="mobileMenuVisible" title="菜单" direction="ltr" size="280px">
      <div v-if="session.user" class="current-user drawer-current-user">
        <span>{{ session.user.username }}</span>
        <el-tag size="small" :type="session.isSuperadmin ? 'success' : 'info'">
          {{ session.isSuperadmin ? "超级管理员" : "普通用户" }}
        </el-tag>
      </div>
      <el-menu class="mobile-drawer-menu" :default-active="activeMenuPath" @select="handleMobileMenuSelect">
        <el-menu-item v-for="item in menuItems" :key="item.index" :index="item.index">
          <el-icon><component :is="item.icon" /></el-icon>
          <span>{{ item.label }}</span>
        </el-menu-item>
      </el-menu>
    </el-drawer>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { ElMessage } from "element-plus/es/components/message/index.mjs";
import {
  Check,
  DArrowLeft,
  DArrowRight,
  Expand,
  Monitor,
  Moon,
  Sunny,
  SwitchButton,
} from "@element-plus/icons-vue";
import { useSessionStore } from "@/modules/auth/stores/session";
import { useThemeStore, type ThemeSetting } from "@/app/stores/theme";
import { confirmDiscardAllUnsavedChanges } from "@/shared/composables/useUnsavedChanges";

const route = useRoute();
const router = useRouter();
const session = useSessionStore();
const theme = useThemeStore();

const menuCollapsed = ref(false);
const mobileMenuVisible = ref(false);

const menuItems = computed(() =>
  router
    .getRoutes()
    .filter((record) => record.meta.menu)
    .filter((record) => !record.meta.superadminOnly || session.isSuperadmin)
    .slice()
    .sort((left, right) => (left.meta.menu?.order ?? 0) - (right.meta.menu?.order ?? 0))
    .map((record) => ({
      index: record.path,
      label: record.meta.menu?.label ?? "",
      icon: record.meta.menu?.icon,
    })),
);
const activeMenuPath = computed(() => route.path);

function handleThemeCommand(command: string): void {
  theme.setTheme(command as ThemeSetting);
}

async function handleLogout(): Promise<void> {
  // 注销前先处理未保存草稿：取消则保持登录并停留在当前页面。
  // 认证失效后的登录导航由 useUnsavedChanges 对公共路由放行。
  if (!(await confirmDiscardAllUnsavedChanges())) return;
  try {
    await session.logout();
  } catch (error) {
    ElMessage.warning(error instanceof Error ? error.message : "退出登录失败");
  } finally {
    await router.replace({ name: "login" });
  }
}

function handleMenuSelect(index: string): void {
  if (route.path !== index) void router.push(index);
}

function handleMobileMenuSelect(index: string): void {
  handleMenuSelect(index);
  mobileMenuVisible.value = false;
}

const mobileBreakpoint = window.matchMedia("(max-width: 900px)");

function handleViewportChange(event: MediaQueryListEvent): void {
  if (!event.matches && mobileMenuVisible.value) {
    mobileMenuVisible.value = false;
  }
}

onMounted(() => {
  mobileBreakpoint.addEventListener("change", handleViewportChange);
});

onUnmounted(() => {
  mobileBreakpoint.removeEventListener("change", handleViewportChange);
});
</script>

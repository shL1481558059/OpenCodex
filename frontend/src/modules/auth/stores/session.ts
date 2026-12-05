import { computed, ref } from "vue";
import { defineStore } from "pinia";
import { HttpError, toErrorMessage } from "@/shared/http/client";
import {
  getSession,
  getSetupStatus,
  loginRequest,
  logoutRequest,
  submitSetup,
} from "../api/session";
import type {
  SessionResponse,
  SessionUser,
  SetupCompleteResponse,
  SetupRequestPayload,
  SystemSettingsSnapshot,
} from "../types";

/**
 * 登录态、初始化状态和权限的唯一事实来源。
 *
 * 启动顺序：路由守卫 `await session.init()` -> 读取 /setup/status -> 读取 /session。
 * 初始化失败不抛给路由，而是记录 `initError`，由 /init-error 路由展示重试入口。
 */
export const useSessionStore = defineStore("session", () => {
  const user = ref<SessionUser | null>(null);
  const authenticated = ref(false);
  const needsSetup = ref(false);
  const setupSettings = ref<SystemSettingsSnapshot | null>(null);
  const initError = ref<string | null>(null);
  const initialized = ref(false);

  const isSuperadmin = computed(() => user.value?.role === "superadmin");
  /** 服务端数据的账号作用域键；退出/切换身份后必须与旧缓存隔离。 */
  const queryScopeKey = computed(() => user.value?.user_id ?? "anonymous");

  let pendingInit: Promise<void> | null = null;
  const resetListeners = new Set<() => void>();

  /** 注册会话清空/身份切换时的回调（用于清空 Query 缓存等）。 */
  function onReset(listener: () => void): () => void {
    resetListeners.add(listener);
    return () => resetListeners.delete(listener);
  }

  function notifyReset(): void {
    for (const listener of resetListeners) listener();
  }

  function applySession(data: SessionResponse | null | undefined): void {
    const nextUser = data?.authenticated === true ? (data?.user ?? null) : null;
    const previousUserId = user.value?.user_id ?? null;
    const nextUserId = nextUser?.user_id ?? null;
    authenticated.value = data?.authenticated === true;
    user.value = nextUser;
    // 同一会话刷新不触发；换成另一个账号时清空所有账号相关缓存。
    if (previousUserId !== null && nextUserId !== null && previousUserId !== nextUserId) {
      notifyReset();
    }
  }

  function reset(): void {
    authenticated.value = false;
    user.value = null;
    notifyReset();
  }

  function expire(): void {
    reset();
  }

  async function refreshSession(): Promise<void> {
    try {
      applySession(await getSession());
    } catch (error) {
      if (error instanceof HttpError && error.isUnauthorized) {
        reset();
        return;
      }
      throw error;
    }
  }

  async function load(): Promise<void> {
    initError.value = null;
    try {
      const status = await getSetupStatus();
      needsSetup.value = status?.setup_required === true;
      setupSettings.value = status?.system_settings ?? null;
      if (!needsSetup.value) {
        await refreshSession();
      }
    } catch (error) {
      initError.value = toErrorMessage(error);
    } finally {
      initialized.value = true;
    }
  }

  /** 幂等的启动初始化；并发调用共享同一个 promise。 */
  async function init(force = false): Promise<void> {
    if (initialized.value && !force) return;
    if (pendingInit) return pendingInit;
    pendingInit = load().finally(() => {
      pendingInit = null;
    });
    return pendingInit;
  }

  async function login(username: string, password: string): Promise<SessionResponse> {
    const data = await loginRequest(username, password);
    applySession(data);
    initError.value = null;
    initialized.value = true;
    return data;
  }

  async function completeSetup(payload: SetupRequestPayload): Promise<SetupCompleteResponse> {
    const data = await submitSetup(payload);
    needsSetup.value = false;
    setupSettings.value = data.system_settings ?? null;
    applySession(data.session);
    initError.value = null;
    initialized.value = true;
    return data;
  }

  async function logout(): Promise<void> {
    try {
      await logoutRequest();
    } finally {
      reset();
    }
  }

  return {
    user,
    authenticated,
    needsSetup,
    setupSettings,
    initError,
    initialized,
    isSuperadmin,
    queryScopeKey,
    onReset,
    init,
    login,
    completeSetup,
    logout,
    refreshSession,
    expire,
    reset,
  };
});

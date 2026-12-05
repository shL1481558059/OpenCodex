import { computed, ref } from "vue";
import { defineStore } from "pinia";

export type ThemeSetting = "light" | "dark" | "system";

const THEME_STORAGE_KEY = "opencodex-theme";
const VALID_THEMES: readonly ThemeSetting[] = ["light", "dark", "system"];
const DARK_QUERY = "(prefers-color-scheme: dark)";

function readStoredTheme(): ThemeSetting {
  try {
    const saved = localStorage.getItem(THEME_STORAGE_KEY);
    if (saved && VALID_THEMES.includes(saved as ThemeSetting)) return saved as ThemeSetting;
  } catch {
    // localStorage 在隐私模式或受限环境下可能不可用，回退到 system。
  }
  return "system";
}

/**
 * 主题是跨页面的客户端状态，唯一事实来源放在 store；
 * 旧模块级 ref 已移除，页面只消费 computed 结果。
 */
export const useThemeStore = defineStore("theme", () => {
  const setting = ref<ThemeSetting>(readStoredTheme());
  const systemPrefersDark = ref(false);
  let mediaQuery: MediaQueryList | null = null;

  const isDark = computed(
    () => setting.value === "dark" || (setting.value === "system" && systemPrefersDark.value),
  );
  const label = computed(() => {
    if (setting.value === "light") return "浅色";
    if (setting.value === "dark") return "深色";
    return "系统";
  });

  function applyToDocument(): void {
    document.documentElement.classList.toggle("dark", isDark.value);
  }

  function syncSystemPreference(): void {
    systemPrefersDark.value = Boolean(window.matchMedia?.(DARK_QUERY).matches);
  }

  function setTheme(next: ThemeSetting): void {
    if (!VALID_THEMES.includes(next)) return;
    setting.value = next;
    try {
      localStorage.setItem(THEME_STORAGE_KEY, next);
    } catch {
      // 持久化失败不应影响当前会话内的主题切换。
    }
    applyToDocument();
  }

  function handleSystemChange(): void {
    syncSystemPreference();
    if (setting.value === "system") applyToDocument();
  }

  function init(): void {
    syncSystemPreference();
    applyToDocument();
    mediaQuery = window.matchMedia?.(DARK_QUERY) ?? null;
    mediaQuery?.addEventListener?.("change", handleSystemChange);
  }

  function dispose(): void {
    mediaQuery?.removeEventListener?.("change", handleSystemChange);
    mediaQuery = null;
  }

  return { setting, isDark, label, setTheme, init, dispose };
});

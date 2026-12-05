import { beforeEach, describe, expect, it, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { useThemeStore } from "./theme";

function stubMatchMedia(matches: boolean) {
  const listeners = new Set<(event: MediaQueryListEvent) => void>();
  const mediaQuery = {
    matches,
    mediaQuery: "",
    addEventListener: (_: string, handler: (event: MediaQueryListEvent) => void) => listeners.add(handler),
    removeEventListener: (_: string, handler: (event: MediaQueryListEvent) => void) => listeners.delete(handler),
    dispatch(matchesNext: boolean) {
      mediaQuery.matches = matchesNext;
      listeners.forEach((handler) => handler({ matches: matchesNext } as MediaQueryListEvent));
    },
  };
  vi.stubGlobal("matchMedia", () => mediaQuery);
  return mediaQuery;
}

describe("theme store", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    localStorage.clear();
    document.documentElement.classList.remove("dark");
  });

  it("默认跟随系统并应用到 document", () => {
    stubMatchMedia(true);
    const store = useThemeStore();
    store.init();
    expect(store.setting).toBe("system");
    expect(store.isDark).toBe(true);
    expect(document.documentElement.classList.contains("dark")).toBe(true);
    store.dispose();
    vi.unstubAllGlobals();
  });

  it("显式设置为 light/dark 会持久化并覆盖系统偏好", () => {
    stubMatchMedia(true);
    const store = useThemeStore();
    store.init();
    store.setTheme("light");
    expect(localStorage.getItem("opencodex-theme")).toBe("light");
    expect(store.isDark).toBe(false);
    expect(store.label).toBe("浅色");
    store.setTheme("dark");
    expect(store.isDark).toBe(true);
    store.dispose();
    vi.unstubAllGlobals();
  });

  it("非法值被忽略", () => {
    stubMatchMedia(false);
    const store = useThemeStore();
    store.init();
    store.setTheme("neon" as never);
    expect(store.setting).toBe("system");
    store.dispose();
    vi.unstubAllGlobals();
  });

  it("系统主题变化只在 system 模式下生效", () => {
    const mediaQuery = stubMatchMedia(false);
    const store = useThemeStore();
    store.init();
    mediaQuery.dispatch(true);
    expect(store.isDark).toBe(true);
    store.setTheme("light");
    mediaQuery.dispatch(true);
    expect(store.isDark).toBe(false);
    store.dispose();
    vi.unstubAllGlobals();
  });

  it("读取本地存储的初始值", () => {
    localStorage.setItem("opencodex-theme", "dark");
    stubMatchMedia(false);
    const store = useThemeStore();
    expect(store.setting).toBe("dark");
    store.init();
    expect(store.isDark).toBe(true);
    store.dispose();
    vi.unstubAllGlobals();
  });
});

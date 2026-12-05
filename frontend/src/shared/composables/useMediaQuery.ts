import { onMounted, onUnmounted, ref, type Ref } from "vue";

/**
 * 响应式媒体查询。
 *
 * 页面不再各自创建 matchMedia 监听并在卸载时手动清理；断点语义集中在这里，
 * 也避免 SSR/测试环境没有 window 时抛错。
 */
export function useMediaQuery(query: string): Ref<boolean> {
  const matches = ref(false);
  let mediaQuery: MediaQueryList | null = null;

  function update(event?: MediaQueryListEvent): void {
    matches.value = event ? event.matches : Boolean(mediaQuery?.matches);
  }

  onMounted(() => {
    if (typeof window === "undefined" || !window.matchMedia) return;
    mediaQuery = window.matchMedia(query);
    update();
    mediaQuery.addEventListener("change", update);
  });

  onUnmounted(() => {
    mediaQuery?.removeEventListener("change", update);
    mediaQuery = null;
  });

  return matches;
}

/**
 * 日志列表实时更新（SSE）。
 *
 * - 页面卸载（路由切换）时由 onScopeDispose 统一 stop，不依赖 props.active；
 * - 加载中不触发刷新（避免与进行中的筛选/翻页请求互相覆盖）；
 * - 关闭实时更新后保留手动刷新按钮。
 */

import { computed, onScopeDispose, ref, type ComputedRef, type Ref } from "vue";
import { createLogsStream } from "../api/logs";

export interface LogsStreamOptions {
  /** 收到 logs 事件后的刷新动作（通常刷新当前页 + 统计）。 */
  onRefresh: () => void;
  /** 当前是否有在途请求；有则跳过本次事件。 */
  isBusy: () => boolean;
}

export interface LogsStreamState {
  enabled: Ref<boolean>;
  label: ComputedRef<string>;
  start: () => void;
  stop: () => void;
  setEnabled: (enabled: boolean) => void;
}

export function useLogsStream(options: LogsStreamOptions): LogsStreamState {
  const enabled = ref(true);
  let started = false;

  const stream = createLogsStream({
    onLogs: () => {
      if (!enabled.value) return;
      if (options.isBusy()) return;
      options.onRefresh();
    }
  });

  function start(): void {
    if (!enabled.value || started) return;
    started = true;
    stream.start();
  }

  function stop(): void {
    started = false;
    stream.stop();
  }

  function setEnabled(next: boolean): void {
    enabled.value = next === true;
    if (enabled.value) start();
    else stop();
  }

  onScopeDispose(() => {
    stop();
  });

  return {
    enabled,
    label: computed(() => (enabled.value ? "实时更新" : "已暂停")),
    start,
    stop,
    setEnabled
  };
}

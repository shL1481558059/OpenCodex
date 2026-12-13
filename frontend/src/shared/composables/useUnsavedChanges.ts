import { onBeforeUnmount, onMounted } from "vue";
import { onBeforeRouteLeave } from "vue-router";
import { ElMessageBox } from "element-plus/es/components/message-box/index.mjs";

export interface UnsavedChangesOptions {
  /** 返回 true 表示存在未保存修改。 */
  isDirty: () => boolean;
  /** 离开确认文案。 */
  message?: string;
  /** 确认函数；默认 Element Plus 确认框，测试可注入。返回 true 表示允许离开。 */
  confirm?: (message: string) => boolean | Promise<boolean>;
  /** 是否同时拦截浏览器刷新/关闭；默认开启。 */
  beforeUnload?: boolean;
}

const DEFAULT_MESSAGE = "当前页面有未保存的修改，离开后修改将丢失。确定离开吗？";

/** 全局脏状态注册表：供注销等非路由导航场景在动作前确认。 */
const dirtyProviders = new Set<() => boolean>();

/** 是否存在任意页面登记了未保存修改。 */
export function hasUnsavedChanges(): boolean {
  for (const isDirty of dirtyProviders) {
    try {
      if (isDirty()) return true;
    } catch {
      // 单个页面判定异常不应让注销流程无法继续。
    }
  }
  return false;
}

/**
 * 注销等动作前的统一确认：存在未保存修改时询问是否放弃。
 * 返回 true 表示可以继续（无脏状态或用户确认放弃）。
 */
export async function confirmDiscardAllUnsavedChanges(): Promise<boolean> {
  if (!hasUnsavedChanges()) return true;
  return confirmDiscardDraft();
}

/** 已确认存在草稿修改时询问是否放弃；取消或关闭确认框保持编辑。 */
export async function confirmDiscardDraft(): Promise<boolean> {
  try {
    await ElMessageBox.confirm("放弃未保存的修改？", "未保存的修改", {
      confirmButtonText: "放弃",
      cancelButtonText: "继续编辑",
      type: "warning",
    });
    return true;
  } catch {
    return false;
  }
}

/** 绑定已有关闭动作：干净状态同步关闭，脏状态仅在确认放弃后关闭并调用 done。 */
export function bindDirtyBeforeClose(
  isDirty: () => boolean,
  close: () => void,
): (done: () => void) => void {
  return (done) => {
    if (!isDirty()) {
      close();
      done();
      return;
    }
    void confirmDiscardDraft().then((discard) => {
      if (!discard) return;
      close();
      done();
    });
  };
}

async function defaultConfirm(message: string): Promise<boolean> {
  try {
    await ElMessageBox.confirm(message, "未保存的修改", {
      confirmButtonText: "离开",
      cancelButtonText: "继续编辑",
      type: "warning",
    });
    return true;
  } catch {
    return false;
  }
}

/**
 * 未保存变更保护。
 *
 * - 路由离开：脏状态下弹出确认，取消则停留在当前页；
 * - **公共路由（登录/初始化/错误页）必须放行**：退出登录或 401 失效后，
 *   不能因为当前页面还有草稿就把用户困在已失效的受保护页面上；
 * - 浏览器刷新/关闭：注册 beforeunload 原生提示；
 * - 页面自己在 setup 中登记脏判定，注销动作可通过全局注册表提前确认。
 */
export function useUnsavedChanges(options: UnsavedChangesOptions): void {
  const message = options.message ?? DEFAULT_MESSAGE;
  const confirm = options.confirm ?? defaultConfirm;
  const watchBeforeUnload = options.beforeUnload !== false;

  dirtyProviders.add(options.isDirty);

  function handleBeforeUnload(event: BeforeUnloadEvent): void {
    if (!options.isDirty()) return;
    event.preventDefault();
    // 兼容旧浏览器：返回非空字符串也会触发原生确认。
    event.returnValue = "";
  }

  onMounted(() => {
    if (watchBeforeUnload && typeof window !== "undefined") {
      window.addEventListener("beforeunload", handleBeforeUnload);
    }
  });

  onBeforeUnmount(() => {
    dirtyProviders.delete(options.isDirty);
    if (watchBeforeUnload && typeof window !== "undefined") {
      window.removeEventListener("beforeunload", handleBeforeUnload);
    }
  });

  onBeforeRouteLeave(async (to) => {
    // 注销/401 会导航到公开路由；认证失效后必须允许离开受保护页面。
    if (to.meta.public) return true;
    if (!options.isDirty()) return true;
    try {
      return await confirm(message);
    } catch {
      return false;
    }
  });
}

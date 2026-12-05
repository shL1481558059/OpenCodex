import { isAbortError } from "@/shared/http/client";

export { isAbortError };

/**
 * 可复用请求作用域：每次 begin() 取消上一次请求并返回新的 signal。
 *
 * 用于「切换测试对象 / 关闭弹窗 / 离开页面」等场景，避免旧响应覆盖新状态。
 */
export interface RequestScope {
  begin(): AbortSignal;
  abort(): void;
  readonly signal: AbortSignal | null;
}

export function createRequestScope(): RequestScope {
  let controller: AbortController | null = null;
  return {
    begin(): AbortSignal {
      controller?.abort();
      controller = new AbortController();
      return controller.signal;
    },
    abort(): void {
      controller?.abort();
      controller = null;
    },
    get signal(): AbortSignal | null {
      return controller?.signal ?? null;
    },
  };
}

/**
 * 代次守卫：异步回调返回前检查是否仍是最新一次调用。
 * 与 AbortController 配合使用，覆盖「取消失效但响应已到」的竞态。
 */
export function createGenerationGuard(): { next(): number; isCurrent(generation: number): boolean } {
  let current = 0;
  return {
    next(): number {
      current += 1;
      return current;
    },
    isCurrent(generation: number): boolean {
      return generation === current;
    },
  };
}

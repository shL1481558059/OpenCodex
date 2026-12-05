import { request } from "@/shared/http/client";

/** 下拉选项（后端 `SelectOption<string>` 序列化的形状）。 */
export interface OwnerOption {
  id: string | number;
  name: string | null;
}

/**
 * `/users/options`：超管在视觉转移里选择配置归属用户的下拉数据源。
 *
 * 该端点属于 users 域，但按「模块之间默认不互相 import」的约定，
 * 本模块只声明自己消费的最小只读形状，避免 system-settings -> users 的依赖。
 */
export function listOwnerOptions(signal?: AbortSignal): Promise<OwnerOption[]> {
  return request<OwnerOption[]>("/users/options", { signal });
}

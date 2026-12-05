/**
 * 把 URL 或 route.fullPath 归一化为应用内部路径。
 *
 * history 模式的 fullPath 带 BASE_URL（默认 /admin/），而 router.resolve/replace
 * 期望的是应用内路径（/dashboard）。登录回跳等场景必须统一归一化，避免出现
 * /admin/admin/dashboard，也避免把外部 URL 当成回跳目标（开放重定向）。
 */
export function normalizeInternalPath(raw: unknown, base: string = import.meta.env.BASE_URL): string | null {
  if (typeof raw !== "string" || raw.length === 0) return null;
  if (!raw.startsWith("/") || raw.startsWith("//")) return null;

  const normalizedBase = base.replace(/\/$/, "");
  let value = raw;
  if (normalizedBase && (value === normalizedBase || value.startsWith(`${normalizedBase}/`))) {
    value = value.slice(normalizedBase.length) || "/";
  }
  if (!value.startsWith("/")) value = `/${value}`;
  return value;
}

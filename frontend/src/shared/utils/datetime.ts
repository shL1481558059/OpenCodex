/** 把 Unix 秒级时间戳格式化为本地时间字符串；空值返回空串。 */
export function formatUnixSeconds(timestamp: number | string | null | undefined): string {
  if (timestamp === null || timestamp === undefined || timestamp === "") return "";
  const value = Number(timestamp);
  if (!Number.isFinite(value) || value <= 0) return "";
  return new Date(value * 1000).toLocaleString();
}

/** 把毫秒时间戳格式化为本地时间字符串。 */
export function formatUnixMillis(timestamp: number | string | null | undefined): string {
  if (timestamp === null || timestamp === undefined || timestamp === "") return "";
  const value = Number(timestamp);
  if (!Number.isFinite(value) || value <= 0) return "";
  return new Date(value).toLocaleString();
}

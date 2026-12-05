import { describe, expect, it } from "vitest";
import { formatUnixMillis, formatUnixSeconds } from "./datetime";

describe("formatUnixSeconds", () => {
  it("空值与非正数返回空串", () => {
    expect(formatUnixSeconds(null)).toBe("");
    expect(formatUnixSeconds(undefined)).toBe("");
    expect(formatUnixSeconds(0)).toBe("");
    expect(formatUnixSeconds("not-a-number")).toBe("");
  });

  it("按秒级时间戳格式化", () => {
    const value = 1_700_000_000;
    expect(formatUnixSeconds(value)).toBe(new Date(value * 1000).toLocaleString());
  });
});

describe("formatUnixMillis", () => {
  it("按毫秒级时间戳格式化", () => {
    const value = 1_700_000_000_000;
    expect(formatUnixMillis(value)).toBe(new Date(value).toLocaleString());
  });
});

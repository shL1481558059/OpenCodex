import { describe, expect, it } from "vitest";
import { createGenerationGuard, createRequestScope } from "./async";

describe("createRequestScope", () => {
  it("每次 begin 取消上一次请求", () => {
    const scope = createRequestScope();
    const first = scope.begin();
    const second = scope.begin();
    expect(first.aborted).toBe(true);
    expect(second.aborted).toBe(false);
    scope.abort();
    expect(second.aborted).toBe(true);
    expect(scope.signal).toBeNull();
  });
});

describe("createGenerationGuard", () => {
  it("只有最新代次被视为有效", () => {
    const guard = createGenerationGuard();
    const first = guard.next();
    expect(guard.isCurrent(first)).toBe(true);
    const second = guard.next();
    expect(guard.isCurrent(first)).toBe(false);
    expect(guard.isCurrent(second)).toBe(true);
  });
});

describe("isAbortError", () => {
  it("识别 AbortError", async () => {
    const { isAbortError } = await import("./async");
    expect(isAbortError(new DOMException("x", "AbortError"))).toBe(true);
    expect(isAbortError(new Error("x"))).toBe(false);
  });
});

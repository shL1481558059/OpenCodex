import { assert, test } from "vitest";
import {
  computeEndToEndTps,
  computeDecodeTps,
  formatTps,
  formatEndToEndTps,
  formatDecodeTps
} from "./logTps";

test("端到端速度按输出 token 除以总耗时计算", () => {
  assert.strictEqual(computeEndToEndTps({ output_tokens: 1000, duration_ms: 10000 }), 100);
});

test("端到端速度接受字符串数值", () => {
  assert.strictEqual(computeEndToEndTps({ output_tokens: "500", duration_ms: "2000" }), 250);
});

test("输出 token 缺失、非数字或非正数时不可计算", () => {
  assert.strictEqual(computeEndToEndTps({ duration_ms: 1000 }), null);
  assert.strictEqual(computeEndToEndTps({ output_tokens: 0, duration_ms: 1000 }), null);
  assert.strictEqual(computeEndToEndTps({ output_tokens: -5, duration_ms: 1000 }), null);
  assert.strictEqual(computeEndToEndTps({ output_tokens: "abc", duration_ms: 1000 }), null);
});

test("总耗时缺失、非数字或非正数时不可计算", () => {
  assert.strictEqual(computeEndToEndTps({ output_tokens: 10 }), null);
  assert.strictEqual(computeEndToEndTps({ output_tokens: 10, duration_ms: 0 }), null);
  assert.strictEqual(computeEndToEndTps({ output_tokens: 10, duration_ms: -1 }), null);
  assert.strictEqual(computeEndToEndTps({ output_tokens: 10, duration_ms: "abc" }), null);
});

test("端到端速度对空日志返回不可计算", () => {
  assert.strictEqual(computeEndToEndTps(null), null);
  assert.strictEqual(computeEndToEndTps(undefined), null);
  assert.strictEqual(computeEndToEndTps({}), null);
});

test("生成速度扣除首 token 延迟", () => {
  assert.strictEqual(computeDecodeTps({ output_tokens: 480, duration_ms: 12000, ttft_ms: 2000 }), 48);
});

test("TTFT 缺失、非正数或不小于总耗时的时候生成速度不可计算", () => {
  assert.strictEqual(computeDecodeTps({ output_tokens: 480, duration_ms: 12000 }), null);
  assert.strictEqual(computeDecodeTps({ output_tokens: 480, duration_ms: 12000, ttft_ms: 0 }), null);
  assert.strictEqual(computeDecodeTps({ output_tokens: 480, duration_ms: 12000, ttft_ms: 12000 }), null);
  assert.strictEqual(computeDecodeTps({ output_tokens: 480, duration_ms: 12000, ttft_ms: 15000 }), null);
  assert.strictEqual(computeDecodeTps({ output_tokens: 480, duration_ms: 12000, ttft_ms: "abc" }), null);
});

test("极小耗时下速度仍然可计算", () => {
  assert.strictEqual(computeEndToEndTps({ output_tokens: 1, duration_ms: 1 }), 1000);
});

test("格式化保留一位小数并带单位", () => {
  assert.strictEqual(formatTps(48.04), "48.0 tok/s");
  assert.strictEqual(formatTps(1000 / 3), "333.3 tok/s");
});

test("不可计算的日志格式化为占位符", () => {
  assert.strictEqual(formatEndToEndTps({ output_tokens: 0, duration_ms: 1000 }), "-");
  assert.strictEqual(formatEndToEndTps(null), "-");
  assert.strictEqual(formatDecodeTps({ output_tokens: 10, duration_ms: 1000, ttft_ms: null }), "-");
});

test("空字符串与非有限数保持不可计算，布尔数值沿原 Number 转换", () => {
  assert.strictEqual(computeEndToEndTps({ output_tokens: "", duration_ms: 1000 }), null);
  assert.strictEqual(computeEndToEndTps({ output_tokens: Infinity, duration_ms: 1000 }), null);
  assert.strictEqual(computeEndToEndTps({ output_tokens: 10, duration_ms: NaN }), null);
  assert.strictEqual(computeEndToEndTps({ output_tokens: true, duration_ms: 1000 }), 1);
  assert.strictEqual(formatTps(false), "-");
});

test("Number 转换异常仍传播，不把坏输入改为空成功", () => {
  const error = new Error("conversion failed");
  let caught: unknown;
  try {
    formatTps({ valueOf() { throw error; } });
  } catch (cause) {
    caught = cause;
  }
  assert.strictEqual(caught, error);
  assert.throws(() => computeEndToEndTps({ output_tokens: Symbol("tokens"), duration_ms: 1000 }), TypeError);
});

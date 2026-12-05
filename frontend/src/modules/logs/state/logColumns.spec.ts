import { describe, expect, it } from "vitest";
import {
  DEFAULT_LOG_COLUMN_KEYS,
  LOG_COLUMN_KEYS,
  moveColumnOrder,
  orderLogColumns,
  visibleLogColumns
} from "./logColumns";

describe("日志列设置规则", () => {
  it("默认可见列 = 全部列 - 请求 ID", () => {
    expect(LOG_COLUMN_KEYS).toContain("request_id");
    expect(DEFAULT_LOG_COLUMN_KEYS).not.toContain("request_id");
    expect(DEFAULT_LOG_COLUMN_KEYS.length).toBe(LOG_COLUMN_KEYS.length - 1);
  });

  it("上移/下移交换相邻列，越界保持原顺序", () => {
    const order = ["a", "b", "c"];
    expect(moveColumnOrder(order, 1, -1)).toEqual(["b", "a", "c"]);
    expect(moveColumnOrder(order, 1, 1)).toEqual(["a", "c", "b"]);
    expect(moveColumnOrder(order, 0, -1)).toEqual(["a", "b", "c"]);
    expect(moveColumnOrder(order, 2, 1)).toEqual(["a", "b", "c"]);
  });

  it("orderLogColumns 忽略未知 key，visibleLogColumns 只保留可见列", () => {
    const ordered = orderLogColumns(["tps", "unknown", "created_at"]);
    expect(ordered.map((column) => column.key)).toEqual(["tps", "created_at"]);
    const visible = visibleLogColumns(LOG_COLUMN_KEYS, ["created_at", "model"]);
    expect(visible.map((column) => column.key)).toEqual(["created_at", "model"]);
  });
});

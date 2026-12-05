import { describe, expect, it } from "vitest";
import { createEditSnapshot, isEditSnapshotDirty } from "./channelEditSnapshot";

describe("createEditSnapshot / isEditSnapshotDirty", () => {
  it("未记录快照时不判脏", () => {
    expect(isEditSnapshotDirty(null, { a: 1 })).toBe(false);
  });

  it("记录快照后未修改不脏", () => {
    const value = { name: "渠道", models: [{ model: "m1", upstream_model: "u1" }] };
    const snapshot = createEditSnapshot(value);
    expect(isEditSnapshotDirty(snapshot, value)).toBe(false);
    // 键顺序不同的等价对象也不应误判。
    expect(isEditSnapshotDirty(snapshot, { models: [{ upstream_model: "u1", model: "m1" }], name: "渠道" })).toBe(
      false,
    );
  });

  it("修改字段、数组或嵌套对象后判脏", () => {
    const snapshot = createEditSnapshot({ name: "渠道", enabled: true, models: [{ model: "m1" }] });
    expect(isEditSnapshotDirty(snapshot, { name: "渠道2", enabled: true, models: [{ model: "m1" }] })).toBe(true);
    expect(isEditSnapshotDirty(snapshot, { name: "渠道", enabled: false, models: [{ model: "m1" }] })).toBe(true);
    expect(isEditSnapshotDirty(snapshot, { name: "渠道", enabled: true, models: [{ model: "m2" }] })).toBe(true);
    expect(isEditSnapshotDirty(snapshot, { name: "渠道", enabled: true, models: [] })).toBe(true);
  });

  it("改为相同值后重新变干净", () => {
    const snapshot = createEditSnapshot({ port: 18080 });
    expect(isEditSnapshotDirty(snapshot, { port: 19000 })).toBe(true);
    expect(isEditSnapshotDirty(snapshot, { port: 18080 })).toBe(false);
  });

  it("字符串快照可用于纯文本草稿", () => {
    const snapshot = createEditSnapshot("a\nb");
    expect(isEditSnapshotDirty(snapshot, "a\nb")).toBe(false);
    expect(isEditSnapshotDirty(snapshot, "a\nb\nc")).toBe(true);
  });
});

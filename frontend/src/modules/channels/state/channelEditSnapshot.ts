// 编辑界面「打开时快照 vs 当前值」的纯逻辑，用于未保存修改判定。
// 不依赖 Vue / Element Plus，可用 node:test / Vitest 直接单测。

export type EditSnapshot = string | null;

function canonicalize(value: unknown): unknown {
  if (Array.isArray(value)) {
    return value.map((item) => canonicalize(item));
  }
  if (value && typeof value === "object") {
    const source = value as Record<string, unknown>;
    const result: Record<string, unknown> = {};
    for (const key of Object.keys(source).sort()) {
      const item = source[key];
      if (item !== undefined) {
        result[key] = canonicalize(item);
      }
    }
    return result;
  }
  return value;
}

/** 记录打开编辑界面时的状态快照（键顺序无关，便于稳定比较）。 */
export function createEditSnapshot(value: unknown): EditSnapshot {
  return JSON.stringify(canonicalize(value ?? null));
}

/** 当前值是否偏离打开时的快照；未记录快照（未打开）时恒为 false。 */
export function isEditSnapshotDirty(snapshot: EditSnapshot, value: unknown): boolean {
  if (snapshot === null) {
    return false;
  }
  return snapshot !== createEditSnapshot(value);
}

import assert from "node:assert/strict";
import { existsSync, readFileSync, readdirSync } from "node:fs";
import { dirname, join } from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath } from "node:url";

/**
 * 全局样式拆分的结构守卫。
 *
 * 拆分后 index.css 只负责按职责 @import；本测试锁定“入口只导入、顺序即级联、
 * 断点不变、无失效选择器回潮”这几个约束，避免后续重构破坏视觉一致性。
 */
const STYLE_DIR = dirname(fileURLToPath(import.meta.url));
const EXPECTED_ORDER = [
  "tokens",
  "base",
  "shell",
  "logs",
  "overlays",
  "settings",
  "channels",
  "access-keys",
  "web-search",
  "responsive",
];
const BREAKPOINTS = ["(max-width: 1500px)", "(max-width: 900px)", "(max-width: 600px)"];

function read(name) {
  const file = join(STYLE_DIR, name + ".css");
  assert.ok(existsSync(file), name + ".css 必须存在");
  const css = readFileSync(file, "utf8");
  assert.ok(css.length > 0, name + ".css 不能为空");
  return css;
}

function importedNames() {
  const entry = read("index");
  return [...entry.matchAll(/@import\s+"\.\/([\w-]+)\.css";/g)].map((match) => match[1]);
}

describe("styles/index.css 入口", () => {
  it("只包含 @import，不直接写规则", () => {
    const entry = read("index");
    const remainder = entry
      .replace(/\/\*[\s\S]*?\*\//g, "")
      .replace(/@import\s+"\.\/[\w-]+\.css";/g, "")
      .trim();
    assert.equal(remainder, "");
  });

  it("按固定级联顺序导入全部拆分文件", () => {
    assert.deepEqual(importedNames(), EXPECTED_ORDER);
  });

  it("目录内每个样式文件都被入口引用且只引用一次", () => {
    const imported = importedNames();
    const all = readdirSync(STYLE_DIR)
      .filter((name) => name.endsWith(".css"))
      .map((name) => name.slice(0, -".css".length))
      .filter((name) => name !== "index")
      .sort();
    assert.equal(new Set(imported).size, imported.length);
    assert.deepEqual(all, [...imported].sort());
  });
});

describe("拆分文件职责与媒体查询", () => {
  it("除入口外不允许嵌套 @import", () => {
    for (const name of EXPECTED_ORDER) {
      assert.doesNotMatch(read(name), /@import/);
    }
  });

  it("每个拆分文件带职责说明", () => {
    for (const name of EXPECTED_ORDER) {
      assert.ok(read(name).trimStart().startsWith("/*"), name + ".css 缺少文件头注释");
    }
  });

  it("只使用既有断点 1500/900/600，且三类断点均有归属", () => {
    const used = new Set();
    for (const name of EXPECTED_ORDER) {
      for (const match of read(name).matchAll(/@media\s+([^{]+)\{/g)) used.add(match[1].trim());
    }
    for (const params of used) assert.ok(BREAKPOINTS.includes(params), "未知断点：" + params);
    for (const params of BREAKPOINTS) assert.ok(used.has(params), params + " 断点不应丢失");
  });

  it("基础工具类与主题变量归属明确", () => {
    assert.match(read("base"), /\.text-muted\s*\{/);
    assert.match(read("base"), /\.full-width\s*\{/);
    assert.match(read("tokens"), /:root\s*\{/);
    assert.match(read("tokens"), /html\.dark\s*\{/);
  });

  it("不包含已确认无引用的失效选择器", () => {
    for (const name of EXPECTED_ORDER) {
      assert.doesNotMatch(read(name), /\.detail-grid\b/);
    }
  });
});

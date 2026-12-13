import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { describe, it } from "node:test";
import { parse as parseSfc } from "@vue/compiler-sfc";
import { parse as parseTemplate } from "@vue/compiler-dom";
import postcss from "postcss";
import ts from "typescript";

const readSfc = path => parseSfc(readFileSync(new URL(path, import.meta.url), "utf8")).descriptor;
const view = readSfc("../views/LogsView.vue");
const css = postcss.parse(readFileSync(new URL("./logList.css", import.meta.url), "utf8"));

describe("logList 共用布局", () => {
  it("页面静态导入一次，原 scoped 共用与移动专属规则不再重复", () => {
    const script = ts.createSourceFile("LogsView.js", view.scriptSetup.content, ts.ScriptTarget.Latest, true, ts.ScriptKind.JS);
    const imports = script.statements.filter(ts.isImportDeclaration).map(statement => statement.moduleSpecifier.text);
    assert.equal(imports.filter(path => path === "../styles/logList.css").length, 1);
    for (const style of view.styles) {
      postcss.parse(style.content).walkRules(rule => {
        assert.ok(!rule.selector.includes(".log-cell-stack"));
        assert.ok(!rule.selector.includes(".token-cell"));
        assert.ok(!rule.selector.includes(".log-mobile-card"));
      });
    }
  });

  it("六条原声明限定两个列表根类，不包含广泛全局选择器或新断点", () => {
    const expected = {
      "log-cell-stack": { display: "flex", "flex-direction": "column", gap: "2px", "line-height": "1.35" },
      "log-cell-stack__line": { display: "flex", "align-items": "center", gap: "4px", "min-width": "0" },
      "log-cell-stack__label": { color: "var(--el-text-color-secondary)", flex: "0 0 auto" },
      "log-cell-stack__value": { "min-width": "0", "word-break": "break-all" },
      "token-cell": { display: "flex", "align-items": "center", gap: "8px", "min-width": "0" },
      "token-cell__pill": { flex: "0 0 auto" },
    };
    let count = 0;
    css.walkRules(rule => {
      const key = rule.selectors[0].split(" .")[1];
      assert.deepEqual(rule.selectors, [`.log-table .${key}`, `.log-mobile-list .${key}`]);
      assert.deepEqual(Object.fromEntries(rule.nodes.map(node => [node.prop, node.value])), expected[key]);
      count += 1;
    });
    assert.equal(count, 6);
    assert.equal(css.nodes.filter(node => node.type === "atrule").length, 0);
  });

  it("两个实际展示根类继续消费同一共用选择器", () => {
    for (const [path, rootClass] of [
      ["../components/LogTable.vue", "log-table"],
      ["../components/LogMobileList.vue", "log-mobile-list"],
    ]) {
      const template = parseTemplate(readSfc(path).template.content);
      const root = template.children.find(node => node.type === 1);
      const classes = root.props.find(prop => prop.type === 6 && prop.name === "class").value.content.split(/\s+/);
      assert.ok(classes.includes(rootClass));
    }
  });
});

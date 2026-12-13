import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { describe, it } from "node:test";
import { parse as parseSfc } from "@vue/compiler-sfc";
import postcss from "postcss";
import ts from "typescript";

const css = postcss.parse(readFileSync(new URL("./channelDialogs.css", import.meta.url), "utf8"));
const { descriptor } = parseSfc(readFileSync(new URL("../views/ChannelsView.vue", import.meta.url), "utf8"));

function declarations(selector) {
  let result;
  css.walkRules(rule => {
    if (rule.selectors.includes(selector)) {
      result = Object.fromEntries(rule.nodes.filter(node => node.type === "decl").map(node => [node.prop, node.value]));
    }
  });
  assert.ok(result, `缺少规则 ${selector}`);
  return result;
}

describe("channelDialogs 模块共用样式", () => {
  it("View 静态导入模块 CSS，原共用规则不再散落在 scoped 样式", () => {
    const script = ts.createSourceFile("ChannelsView.ts", descriptor.scriptSetup.content, ts.ScriptTarget.Latest, true, ts.ScriptKind.TS);
    const imports = script.statements.filter(ts.isImportDeclaration).map(statement => statement.moduleSpecifier.text);
    assert.equal(imports.filter(path => path === "../styles/channelDialogs.css").length, 1);
    for (const style of descriptor.styles) {
      postcss.parse(style.content).walkRules(rule => {
        assert.ok(!rule.selector.includes(".channel-mobile-dialog"));
        assert.ok(!rule.selector.includes(".channel-test-dialog"));
        assert.ok(!rule.selectors.includes(".advanced-collapse"));
      });
    }
  });

  it("保留 11 条领域规则和原 767px 断点，不遗留 Vue global 伪类", () => {
    const media = [];
    let count = 0;
    css.walkAtRules("media", rule => media.push(rule.params));
    assert.deepEqual(media, ["(max-width: 767px)"]);
    css.walkRules(rule => {
      count += 1;
      for (const selector of rule.selectors) {
        assert.ok(selector.startsWith(".channel-mobile-dialog") || selector.startsWith(".channel-test-dialog"));
        assert.ok(!selector.includes(":global"));
      }
    });
    assert.equal(count, 11);
  });

  it("全屏、正文和 footer 保留原固定布局与安全区域", () => {
    assert.deepEqual(declarations(".channel-mobile-dialog.is-fullscreen"), {
      display: "flex", height: "100dvh", "max-width": "100vw", margin: "0", overflow: "hidden", "flex-direction": "column",
    });
    assert.deepEqual(declarations(".channel-mobile-dialog .el-dialog__body"), {
      flex: "1", "min-width": "0", "min-height": "0", padding: "14px 16px", overflow: "auto",
    });
    assert.deepEqual(declarations(".channel-mobile-dialog .el-dialog__footer"), {
      "flex-shrink": "0", padding: "10px 16px calc(10px + env(safe-area-inset-bottom))",
      "border-top": "1px solid var(--el-border-color-lighter)",
    });
  });

  it("标题、按钮、输入与诊断正文保留原尺寸和溢出规则", () => {
    assert.equal(declarations(".channel-mobile-dialog .el-dialog__title")["font-size"], "16px");
    assert.equal(declarations(".channel-mobile-dialog .el-button")["min-height"], "44px");
    assert.equal(declarations(".channel-mobile-dialog .el-input__inner")["font-size"], "16px");
    assert.equal(declarations(".channel-mobile-dialog .el-textarea__inner")["font-size"], "16px");
    assert.deepEqual(declarations(".channel-test-dialog .channel-test-json"), {
      "max-width": "100%", "overflow-x": "auto", "overflow-wrap": "anywhere",
    });
  });
});

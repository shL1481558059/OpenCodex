import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { describe, it } from "node:test";
import { parse } from "@vue/compiler-sfc";
import postcss from "postcss";
import selectorParser from "postcss-selector-parser";
import ts from "typescript";

const sfc = name => parse(readFileSync(new URL(name, import.meta.url), "utf8")).descriptor;
const styles = name => postcss.parse(sfc(name).styles[0].content);
function declaration(name, selector, media = null) {
  let found;
  styles(name).walkRules(rule => {
    if (!rule.selectors.includes(selector)) return;
    const context = rule.parent.type === "atrule" ? rule.parent.params : null;
    if (context !== media) return;
    found = Object.fromEntries(rule.nodes.filter(node => node.type === "decl").map(node => [node.prop, node.value]));
  });
  assert.ok(found, `Missing ${name} ${selector} ${media}`);
  return found;
}

describe("Catalog 展示职责与冻结契约", () => {
  it("共享 Form 保留运行时 props/default、单一 catalogText model 与冻结 JS 路径", () => {
    const descriptor = sfc("./ModelEditorForm.vue");
    assert.equal(descriptor.scriptSetup.lang, "ts");
    const script = ts.createSourceFile("form.ts", descriptor.scriptSetup.content, ts.ScriptTarget.Latest, true);
    const calls = [];
    function visit(node) {
      if (ts.isCallExpression(node) && ts.isIdentifier(node.expression)) calls.push(node);
      ts.forEachChild(node, visit);
    }
    visit(script);
    const props = calls.find(call => call.expression.text === "defineProps").arguments[0];
    assert.deepEqual(props.properties.map(property => property.name.text), ["draft", "providers", "channel", "isMobile"]);
    const unwrap = node => ts.isAsExpression(node) ? unwrap(node.expression) : node;
    const option = (name, key) => props.properties.find(property => property.name.text === name).initializer.properties.find(property => property.name.text === key).initializer;
    assert.equal(unwrap(option("draft", "type")).text, "Object");
    assert.equal(option("draft", "required").kind, ts.SyntaxKind.TrueKeyword);
    assert.equal(unwrap(option("providers", "type")).text, "Array");
    assert.equal(option("providers", "default").body.kind, ts.SyntaxKind.ArrayLiteralExpression);
    for (const name of ["channel", "isMobile"]) assert.equal(props.properties.find(property => property.name.text === name).initializer.text, "Boolean");
    const models = calls.filter(call => call.expression.text === "defineModel");
    assert.equal(models.length, 1);
    assert.equal(models[0].arguments[0].text, "catalogText");
    assert.equal(models[0].arguments[1].properties.find(property => property.name.text === "default").initializer.text, "{}");
    assert.equal(calls.filter(call => call.expression.text === "defineEmits").length, 0);
    const imports = script.statements.filter(ts.isImportDeclaration).map(statement => statement.moduleSpecifier.text);
    assert.ok(imports.includes("../state/modelEditorState.js"));
    assert.ok(imports.includes("../state/pricingOffPeak.js"));
    for (const path of ["../state/modelEditorState.js", "../state/pricingOffPeak.js"]) assert.ok(readFileSync(new URL(path, import.meta.url), "utf8").length > 0);
  });

  it("页面不再持有已迁移展示的 scoped 私有规则", () => {
    styles("../views/ModelCatalogView.vue").walkRules(rule => {
      selectorParser().astSync(rule.selector).walkClasses(node => {
        assert.ok(!node.value.startsWith("model-card"));
        assert.ok(!node.value.startsWith("catalog-import"));
        assert.ok(!["match-pattern", "mobile-model-list", "mobile-pagination", "pagination-wrap",
          "toolbar-query", "toolbar-status", "toolbar-actions", "batch-action-button", "batch-delete-button", "catalog-file-input"].includes(node.value));
      });
    });
  });

  it("原关键声明与 767/380px 响应式规则随组件归位", () => {
    assert.equal(declaration("./ModelCatalogToolbar.vue", ".toolbar-query").width, "260px");
    assert.equal(declaration("./ModelCatalogToolbar.vue", ".toolbar-status").width, "120px");
    assert.deepEqual(declaration("./ModelCatalogToolbar.vue", ".catalog-file-input"), { display: "none" });
    assert.equal(declaration("./ModelCatalogToolbar.vue", ".model-catalog-page .toolbar-actions", "(max-width: 767px)")["grid-template-columns"], "repeat(2, minmax(0, 1fr))");
    const card = declaration("./ModelCatalogTable.vue", ".model-card", "(max-width: 767px)");
    assert.equal(card.padding, "14px");
    assert.equal(card["border-radius"], "6px");
    assert.equal(declaration("./ModelCatalogTable.vue", ".model-card-meta", "(max-width: 380px)")["grid-template-columns"], "1fr");
    assert.equal(declaration("./ModelCatalogImportDialog.vue", ".catalog-import-summary").gap, "8px");
    assert.equal(declaration("./ModelCatalogImportDialog.vue", ".catalog-import-loading")["min-height"], "120px");
    assert.equal(declaration("./ModelCatalogImportDialog.vue", ".catalog-import-summary > div", "(max-width: 767px)")["flex-direction"], "column");
  });
});

/**
 * model-catalog 模块公开入口。
 *
 * 跨模块复用只允许经由本文件（见 ARCHITECTURE.md §9）。当前已登记的跨模块依赖
 * （channels -> components/ModelEditorForm.vue、state/modelEditorState.js、
 * state/pricingOffPeak.js）为冻结契约，保持原有路径直接引用，不在本入口重复导出。
 */
export * from "./api/modelCatalog";
export * from "./types";
export * from "./state/modelCatalogQuery";
export * from "./state/modelCatalogPresentation";
export * from "./state/modelCatalogImportFlow";
export * from "./state/modelEditorDraft";
export { useModelCatalogProviders, emptyProviderDraft } from "./composables/useModelCatalogProviders";
export { useModelCatalogModels } from "./composables/useModelCatalogModels";
export { useModelCatalogEditor } from "./composables/useModelCatalogEditor";
export { useModelCatalogBatch } from "./composables/useModelCatalogBatch";
export { useModelCatalogImport } from "./composables/useModelCatalogImport";

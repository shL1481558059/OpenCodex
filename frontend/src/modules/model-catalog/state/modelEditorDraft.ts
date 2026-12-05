import {
  buildModelEditorPayload,
  createModelEditorDraft,
  modelCatalogText,
} from "./modelEditorState.js";
import type { ModelInfo, ModelInfoUpsertPayload } from "../api/modelCatalog";
import type { ModelEditorDraft } from "../types";

/**
 * `modelEditorState.js` 的类型化门面。
 *
 * 该 JS 模块的文件路径与导出名被 channels 模块冻结（不得改扩展名/导出），
 * 因此这里只补充 TypeScript 侧的显式签名，让 model-catalog 内部拿到强类型草稿，
 * 同时保持既有实现与渠道侧调用完全不变。
 */

export function createEditorDraft(
  model: ModelInfo | null = null,
  providerCode = "",
): ModelEditorDraft {
  return createModelEditorDraft(model as never, providerCode) as unknown as ModelEditorDraft;
}

export function buildEditorPayload(
  draft: ModelEditorDraft,
  catalogText: string,
): ModelInfoUpsertPayload {
  return buildModelEditorPayload(draft as never, catalogText) as ModelInfoUpsertPayload;
}

export function editorCatalogText(model: ModelInfo | null = null, modelKey = ""): string {
  return modelCatalogText(model as never, modelKey);
}

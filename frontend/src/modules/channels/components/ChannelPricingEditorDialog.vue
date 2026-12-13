<template>
  <el-dialog
    v-model="visible"
    :title="title"
    width="880px"
    :fullscreen="isMobile"
    class="model-editor-dialog"
    append-to-body
    :before-close="beforeClose"
  >
    <ModelEditorForm
      :draft="draft"
      :providers="providers"
      :is-mobile="isMobile"
      v-model:catalog-text="catalogText"
      channel
    />

    <template #footer>
      <div class="drawer-footer">
        <el-button @click="emit('cancel')">取消</el-button>
        <el-button type="primary" :loading="saving" @click="emit('save')">保存</el-button>
      </div>
    </template>
  </el-dialog>
</template>

<script setup lang="ts">
import type { DialogBeforeCloseFn } from "element-plus";
import ModelEditorForm from "@/modules/model-catalog/components/ModelEditorForm.vue";
import type { createModelEditorDraft } from "@/modules/model-catalog/state/modelEditorState.js";
import type { ModelProvider } from "../api/channels";

defineProps<{
  title: string;
  isMobile: boolean;
  draft: ReturnType<typeof createModelEditorDraft>;
  providers: ModelProvider[];
  saving: boolean;
  beforeClose: DialogBeforeCloseFn;
}>();
const visible = defineModel<boolean>({ required: true });
const catalogText = defineModel<string>("catalogText", { required: true });

// 共享编辑器借用原草稿；dirty、保存、恢复和关闭仍在原定价状态中。
const emit = defineEmits<{ cancel: []; save: [] }>();
</script>

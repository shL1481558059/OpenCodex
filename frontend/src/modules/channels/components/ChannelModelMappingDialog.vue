<template>
  <el-dialog
    v-model="visible"
    title="批量编辑模型映射"
    width="640px"
    :fullscreen="isMobile"
    class="channel-mobile-dialog"
    :before-close="beforeClose"
  >
    <el-input
      v-model="text"
      type="textarea"
      :rows="16"
      placeholder="每行一个映射，格式：请求模型,上游模型&#10;例如：&#10;gpt-4o,gpt-4o-2024-08-06&#10;claude-3-5-sonnet,claude-3-5-sonnet-20241022"
    />
    <template #footer>
      <div class="drawer-footer">
        <el-button @click="emit('cancel')">取消</el-button>
        <el-button type="primary" @click="emit('apply')">确定</el-button>
      </div>
    </template>
  </el-dialog>
</template>

<script setup lang="ts">
import type { DialogBeforeCloseFn } from "element-plus";

defineProps<{ isMobile: boolean; beforeClose: DialogBeforeCloseFn }>();
const visible = defineModel<boolean>({ required: true });
const text = defineModel<string>("text", { required: true });

// 文本与确认策略由原映射状态持有，展示只转发输入和命令。
const emit = defineEmits<{ cancel: []; apply: [] }>();
</script>

<template>
  <el-dialog
    v-model="visible"
    title="发现模型"
    width="720px"
    :fullscreen="isMobile"
    class="channel-mobile-dialog discover-models-dialog"
  >
    <el-table
      v-if="!isMobile"
      ref="tableRef"
      :data="rows"
      row-key="model"
      max-height="420"
      empty-text="未发现模型"
      @selection-change="emit('selection-change', $event)"
    >
      <el-table-column type="selection" width="48" :selectable="isSelectable" />
      <el-table-column prop="model" label="模型" min-width="260" show-overflow-tooltip />
      <el-table-column label="映射状态" width="120">
        <template #default="{ row }">
          <el-tag :type="row.exists ? 'info' : 'success'">
            {{ row.exists ? "已存在" : "可添加" }}
          </el-tag>
        </template>
      </el-table-column>
    </el-table>
    <div v-else class="discover-model-list">
      <div v-if="rows.length === 0" class="model-mapping-empty">未发现模型</div>
      <div v-for="row in rows" :key="row.model" class="discover-model-card">
        <el-checkbox
          :model-value="isSelected(row.model)"
          :disabled="row.exists"
          @change="emit('select-model', row, $event)"
        />
        <span class="discover-model-card__name">{{ row.model }}</span>
        <el-tag size="small" :type="row.exists ? 'info' : 'success'">
          {{ row.exists ? "已存在" : "可添加" }}
        </el-tag>
      </div>
    </div>

    <template #footer>
      <div class="drawer-footer">
        <el-button @click="visible = false">取消</el-button>
        <el-button
          type="primary"
          :disabled="selectedCount === 0"
          @click="emit('add')"
        >
          添加到模型映射
        </el-button>
      </div>
    </template>
  </el-dialog>
</template>

<script setup lang="ts">
import { ref } from "vue";
import type { CheckboxValueType, TableInstance } from "element-plus";
import type { DiscoveredModelRow } from "../composables/useChannelModelDiscovery";

defineProps<{
  rows: DiscoveredModelRow[];
  isMobile: boolean;
  selectedCount: number;
  isSelected: (model: string) => boolean;
}>();
const visible = defineModel<boolean>({ required: true });
const emit = defineEmits<{
  "selection-change": [rows: DiscoveredModelRow[]];
  "select-model": [row: DiscoveredModelRow, checked: CheckboxValueType];
  add: [];
}>();

function isSelectable(row: DiscoveredModelRow): boolean {
  return !row.exists;
}

// 默认全选与跨布局恢复仍由原状态/页面协调，移动时表格引用为空。
const tableRef = ref<TableInstance | null>(null);
defineExpose({ tableRef });
</script>

<style scoped>
.discover-model-list {
  display: grid;
  gap: 10px;
  min-width: 0;
}

.model-mapping-empty {
  padding: 24px 12px;
  color: var(--el-text-color-secondary);
  text-align: center;
}

.discover-model-card {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: center;
  gap: 10px;
  min-width: 0;
  min-height: 44px;
  padding: 8px 10px;
  border-bottom: 1px solid var(--el-border-color-extra-light);
}

.discover-model-card__name {
  min-width: 0;
  overflow-wrap: anywhere;
}

@media (max-width: 767px) {

  .discover-model-card > :deep(.el-checkbox) {
    min-width: 44px;
    min-height: 44px;
    margin-right: 0;
    justify-content: center;
  }
}
</style>

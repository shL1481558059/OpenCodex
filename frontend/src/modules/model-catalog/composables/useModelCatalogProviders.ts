import { computed, onScopeDispose, reactive, ref, watch, type Ref } from "vue";
import { isAbortError, toErrorMessage } from "@/shared/http/client";
import { createRequestScope } from "@/shared/utils/async";
import {
  createModelProvider,
  deleteModelProvider,
  listModelProviders,
  updateModelProvider,
  type ModelProvider,
  type ModelProviderUpsertPayload,
} from "../api/modelCatalog";
import { nextProviderSortOrder, validateProviderDraft } from "../state/modelCatalogPresentation";
import type { ProviderDraft } from "../types";

/** 供应商提交结果：页面据此决定是否刷新/切换模型列表以及是否继续新增模型。 */
export interface ProviderSubmitResult {
  /** true 表示新增，false 表示更新。 */
  created: boolean;
  /** 服务端确认的供应商编码。 */
  code: string;
  /** 新增供应商时用户原本想继续新增模型。 */
  continueToModel: boolean;
}

export interface UseModelCatalogProvidersOptions {
  /** 页面持有提示，调用时机沿原加载/保存/删除流程。 */
  onSuccess: (message: string) => void;
  onError: (message: string) => void;
}

export function emptyProviderDraft(sortOrder = 0): ProviderDraft {
  return {
    id: null,
    code: "",
    name: "",
    sort_order: sortOrder,
    enabled: true,
  };
}

/**
 * 供应商列表加载与供应商编辑弹窗状态。
 *
 * 列表加载可被下一次刷新替代：使用请求作用域 + 代次守卫，避免旧响应覆盖新列表。
 * 提交失败保留草稿并提示；成功后才关闭弹窗并刷新列表。
 */
export function useModelCatalogProviders(options: UseModelCatalogProvidersOptions) {
  const providers: Ref<ModelProvider[]> = ref([]);
  const providersLoading = ref(false);
  const providersLoadFailed = ref(false);
  const providerDraft = reactive<ProviderDraft>(emptyProviderDraft());
  const providerDialogVisible = ref(false);
  const providerSaving = ref(false);
  const createModelAfterProvider = ref(false);
  /** 打开供应商弹窗时的草稿快照签名；null 表示弹窗未打开，不参与脏判定。 */
  const providerDraftSnapshot = ref<string | null>(null);

  const requestScope = createRequestScope();
  let generation = 0;
  let disposed = false;

  onScopeDispose(() => {
    disposed = true;
    requestScope.abort();
  });

  function providerDraftSignature(): string {
    return JSON.stringify([
      providerDraft.id,
      providerDraft.code,
      providerDraft.name,
      providerDraft.sort_order,
      providerDraft.enabled,
    ]);
  }

  /** 供应商弹窗是否相对打开时快照有修改（打开但未修改不算脏）。 */
  const providerDraftDirty = computed(
    () =>
      providerDraftSnapshot.value !== null &&
      providerDraftSignature() !== providerDraftSnapshot.value,
  );

  // 任何路径关闭弹窗（保存成功 / 取消 / before-close）都要重置脏状态。
  watch(
    providerDialogVisible,
    (visible) => {
      if (!visible) providerDraftSnapshot.value = null;
    },
    { flush: "sync" },
  );

  async function load(): Promise<boolean> {
    const current = ++generation;
    const signal = requestScope.begin();
    providersLoading.value = true;
    providersLoadFailed.value = false;
    try {
      const data = await listModelProviders(false, signal);
      if (current !== generation || disposed) return false;
      providers.value = Array.isArray(data?.providers) ? data.providers : [];
      return true;
    } catch (error) {
      if (isAbortError(error) || current !== generation || disposed) return false;
      providersLoadFailed.value = true;
      options.onError(toErrorMessage(error));
      return false;
    } finally {
      if (current === generation) providersLoading.value = false;
    }
  }

  function openCreateDialog(continueToModel = false): void {
    createModelAfterProvider.value = continueToModel;
    Object.assign(providerDraft, emptyProviderDraft(nextProviderSortOrder(providers.value)));
    providerDraftSnapshot.value = providerDraftSignature();
    providerDialogVisible.value = true;
  }

  function openEditDialog(provider: ModelProvider): void {
    createModelAfterProvider.value = false;
    Object.assign(providerDraft, {
      id: provider.id,
      code: provider.code || "",
      name: provider.name || "",
      sort_order: Number(provider.sort_order || 0),
      enabled: provider.enabled !== false,
    });
    providerDraftSnapshot.value = providerDraftSignature();
    providerDialogVisible.value = true;
  }

  async function submit(): Promise<ProviderSubmitResult | null> {
    if (providerSaving.value) return null;
    providerSaving.value = true;
    try {
      const { code, name } = validateProviderDraft(providerDraft);
      const payload: ModelProviderUpsertPayload = {
        code,
        name,
        enabled: providerDraft.enabled !== false,
        sort_order: Number(providerDraft.sort_order || 0),
      };

      if (providerDraft.id) {
        await updateModelProvider(providerDraft.id, payload);
        if (disposed) return null;
        providerDialogVisible.value = false;
        if (!(await load())) return null;
        options.onSuccess("供应商已更新");
        return { created: false, code, continueToModel: false };
      }

      const data = await createModelProvider(payload);
      if (disposed) return null;
      const createdCode = data?.provider?.code || code;
      const continueToModel = createModelAfterProvider.value;
      createModelAfterProvider.value = false;
      providerDialogVisible.value = false;
      if (!(await load())) return null;
      options.onSuccess("供应商已新增");
      return { created: true, code: createdCode, continueToModel };
    } catch (error) {
      if (isAbortError(error)) return null;
      options.onError(toErrorMessage(error));
      return null;
    } finally {
      providerSaving.value = false;
    }
  }

  /** 删除供应商；确认弹窗和成功提示由页面负责，这里只做请求与错误提示。 */
  async function remove(provider: ModelProvider): Promise<boolean> {
    try {
      await deleteModelProvider(provider.id);
      if (disposed) return false;
      return true;
    } catch (error) {
      if (isAbortError(error)) return false;
      options.onError(toErrorMessage(error));
      return false;
    }
  }

  return {
    providers,
    providersLoading,
    providersLoadFailed,
    providerDraft,
    providerDraftDirty,
    providerDialogVisible,
    providerSaving,
    createModelAfterProvider,
    load,
    openCreateDialog,
    openEditDialog,
    submit,
    remove,
  };
}

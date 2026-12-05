export const MODEL_CATALOG_TYPE = "model_catalog";
export const MODEL_CATALOG_VERSION = 2;
// v1 没有峰谷字段，读入后按未启用处理，再以 v2 提交给后端。
export const SUPPORTED_MODEL_CATALOG_VERSIONS = [1, 2];

export function createModelCatalogImportState() {
  return {
    phase: "idle",
    fileName: "",
    document: null,
    dryRun: null,
    errors: [],
    confirmed: false,
    preview: false,
    origin: "file",
    overwriteConfirmed: false
  };
}

export function parseModelCatalogFile(text, _fileName) {
  let parsed;
  try {
    parsed = JSON.parse(text);
  } catch {
    throw new Error("文件不是合法 JSON");
  }

  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new Error("导入文件必须是 JSON 对象");
  }
  if (parsed.type !== MODEL_CATALOG_TYPE) {
    throw new Error("文件类型必须是 model_catalog");
  }
  if (!SUPPORTED_MODEL_CATALOG_VERSIONS.includes(parsed.version)) {
    throw new Error("仅支持版本 1 或 2 的导入文件");
  }
  if (!Array.isArray(parsed.providers)) {
    throw new Error("providers 必须是数组");
  }
  if (!Array.isArray(parsed.models)) {
    throw new Error("models 必须是数组");
  }

  return {
    ...parsed,
    type: MODEL_CATALOG_TYPE,
    version: MODEL_CATALOG_VERSION,
    providers: parsed.providers.map((item) => normalizeProvider(item)),
    models: parsed.models.map((item) => normalizeModel(item))
  };
}

export function applyModelCatalogDryRun(state, fileName, document, result) {
  state.phase = result?.dry_run ? "preview" : "error";
  state.fileName = fileName;
  state.document = document;
  state.dryRun = result || null;
  state.errors = Array.isArray(result?.errors) ? result.errors.slice() : [];
  state.confirmed = false;
  state.preview = result?.dry_run === true;
  state.overwriteConfirmed = false;
  return state;
}

export function applyModelCatalogImport(state, result) {
  state.phase = result?.dry_run ? "preview" : "done";
  state.dryRun = result || null;
  state.errors = Array.isArray(result?.errors) ? result.errors.slice() : [];
  state.confirmed = result?.dry_run === false;
  state.preview = false;
  state.overwriteConfirmed = false;
  return state;
}

export function failModelCatalogImport(state, message) {
  state.phase = "error";
  state.dryRun = null;
  state.errors = [message].filter(Boolean);
  state.confirmed = false;
  state.preview = false;
  state.overwriteConfirmed = false;
  return state;
}

export function resetModelCatalogImport(state) {
  Object.assign(state, createModelCatalogImportState());
  return state;
}

export function importSummary(state) {
  if (!state.dryRun) return "";
  const providers = state.dryRun.providers || {};
  const models = state.dryRun.models || {};
  if (state.origin === "sync" || state.origin === "overwrite") {
    const parts = [
      `供应商新增 ${providers.created || 0}`,
      `无变化 ${providers.unchanged || 0}`,
      `模型新增 ${models.created || 0}`
    ];
    if (state.origin === "sync") {
      parts.push(`跳过 ${state.dryRun.skipped || 0}`);
    }
    if (state.origin === "overwrite") {
      const overwritten = (state.dryRun.overwritten_model_keys || []).length;
      parts.push(`覆盖 ${overwritten}`);
    }
    return parts.join("，");
  }
  return [
    `供应商新增 ${providers.created || 0}`,
    `更新 ${providers.updated || 0}`,
    `无变化 ${providers.unchanged || 0}`
  ].join("，");
}

export function syncModelKeys(state) {
  if (!state.dryRun) return { created: [], skipped: [], overwritten: [] };
  return {
    created: state.dryRun.created_model_keys || [],
    skipped: state.dryRun.skipped_model_keys || [],
    overwritten: state.dryRun.overwritten_model_keys || []
  };
}

function normalizeProvider(item) {
  if (!item || typeof item !== "object" || Array.isArray(item)) {
    throw new Error("providers 内存在非法条目");
  }
  return {
    code: String(item.code || "").trim().toLowerCase(),
    name: String(item.name || "").trim(),
    enabled: item.enabled !== false,
    sort_order: Number(item.sort_order || 0)
  };
}

function normalizeModel(item) {
  if (!item || typeof item !== "object" || Array.isArray(item)) {
    throw new Error("models 内存在非法条目");
  }
  const matchPattern = String(item.match_pattern || "").trim();
  const matchPatterns = [...new Set(
    (Array.isArray(item.match_patterns) ? item.match_patterns : [matchPattern])
      .map((pattern) => String(pattern || "").trim())
      .filter(Boolean)
  )];
  const pricing = item.pricing == null
    ? null
    : {
        currency: String(item.pricing?.currency || "USD").trim().toUpperCase() || "USD",
        enabled: item.pricing?.enabled !== false,
        time_zone: String(item.pricing?.time_zone || "").trim(),
        off_peak_windows: Array.isArray(item.pricing?.off_peak_windows)
          ? item.pricing.off_peak_windows.map((window) => normalizeOffPeakWindow(window))
          : [],
        rules: Array.isArray(item.pricing?.rules)
          ? item.pricing.rules.map((rule) => normalizeRule(rule))
          : []
      };
  return {
    provider_code: String(item.provider_code || "").trim().toLowerCase(),
    model_key: String(item.model_key || "").trim(),
    display_name: String(item.display_name || "").trim(),
    description: String(item.description || "").trim(),
    match_type: String(item.match_type || "exact").trim().toLowerCase(),
    match_pattern: matchPattern || matchPatterns[0] || "",
    match_patterns: matchPatterns,
    catalog: item.catalog && typeof item.catalog === "object" && !Array.isArray(item.catalog)
      ? item.catalog
      : {},
    capabilities: item.capabilities && typeof item.capabilities === "object" && !Array.isArray(item.capabilities)
      ? item.capabilities
      : {},
    enabled: item.enabled !== false,
    pricing
  };
}

function normalizeRule(rule) {
  if (!rule || typeof rule !== "object" || Array.isArray(rule)) {
    throw new Error("pricing.rules 内存在非法条目");
  }
  return {
    billing_item: String(rule.billing_item || "").trim().toLowerCase(),
    billing_mode: String(rule.billing_mode || "per_million_tokens").trim().toLowerCase(),
    unit_price: Number(rule.unit_price || 0),
    tiers: Array.isArray(rule.tiers)
      ? rule.tiers.map((tier) => ({
          up_to: tier?.up_to == null || tier?.up_to === "" ? null : Number(tier.up_to),
          unit_price: Number(tier?.unit_price || 0)
        }))
      : [],
    off_peak_enabled: rule.off_peak_enabled === true,
    off_peak_unit_price: Number(rule.off_peak_unit_price || 0),
    off_peak_tiers: Array.isArray(rule.off_peak_tiers)
      ? rule.off_peak_tiers.map((tier) => ({
          up_to: tier?.up_to == null || tier?.up_to === "" ? null : Number(tier.up_to),
          unit_price: Number(tier?.unit_price || 0)
        }))
      : [],
    enabled: rule.enabled !== false
  };
}

function normalizeOffPeakWindow(window) {
  if (!window || typeof window !== "object" || Array.isArray(window)) {
    throw new Error("pricing.off_peak_windows 内存在非法条目");
  }
  return {
    start: String(window.start || "").trim(),
    end: String(window.end || "").trim(),
    days: Array.isArray(window.days) ? window.days.map((day) => Number(day)) : []
  };
}

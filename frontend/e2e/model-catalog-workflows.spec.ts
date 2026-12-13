import { expect, test, type Page } from "@playwright/test";
import { expectNoPageIssues, findMenuPage, gotoPage, login, trackPageIssues } from "./helpers";

function model(id: string, enabled = false) {
  return {
    id, enabled, provider_code: "openai", provider_name: "OpenAI", model_key: `model-${id}`,
    display_name: `Model ${id}`, match_type: "exact", match_pattern: `model-${id}`,
    match_patterns: [`model-${id}`], catalog: {} as Record<string, unknown>,
    capabilities: {} as Record<string, unknown>, pricing: null as Record<string, unknown> | null, source: "manual",
  };
}

async function setup(page: Page, oneEnabled = false, count = 2) {
  let providers = [
    { id: "provider-openai", code: "openai", name: "OpenAI", enabled: true, sort_order: 10 },
    { id: "provider-free", code: "free", name: "Free", enabled: true, sort_order: 20 },
  ];
  let models = [model("one", oneEnabled), model("two")];
  models.push(...Array.from({ length: Math.max(0, count - 2) }, (_unused, index) => model(`extra-${index}`)));
  const writes: Array<{ path: string; method: string; body: Record<string, unknown> }> = [];
  const state = {
    partialBatch: false, failNextModels: false, modelReads: 0, providerReads: 0,
    syncNoNew: false, syncGate: null as Promise<void> | null,
    syncCalls: [] as Array<{ mode: string | null; dryRun: string | null }>,
    importCalls: 0,
    imported: [] as Array<{ dryRun: string | null; document: Record<string, unknown> }>,
  };
  await page.route(/\/model-providers(?:\/[^/?]+)?(?:\?.*)?$/, async route => {
    const request = route.request();
    const url = new URL(request.url());
    if (request.method() === "GET") {
      state.providerReads += 1;
      await route.fulfill({ json: { providers } });
      return;
    }
    const body = request.method() === "DELETE" ? {} : request.postDataJSON() as Record<string, unknown>;
    writes.push({ path: url.pathname, method: request.method(), body });
    const id = url.pathname.split("/").at(-1)!;
    if (request.method() === "POST") {
      const provider = { id: "provider-new", code: String(body.code), name: String(body.name),
        enabled: body.enabled !== false, sort_order: Number(body.sort_order) };
      providers.push(provider);
      await route.fulfill({ json: { provider } });
    } else if (request.method() === "PATCH") {
      providers = providers.map(provider => provider.id === id ? {
        ...provider, name: String(body.name), enabled: body.enabled !== false, sort_order: Number(body.sort_order),
      } : provider);
      await route.fulfill({ json: { provider: providers.find(provider => provider.id === id) } });
    } else {
      expect(request.method()).toBe("DELETE");
      providers = providers.filter(provider => provider.id !== id);
      await route.fulfill({ json: {} });
    }
  });
  await page.route(/\/model-infos(?:\/[^/?]+)?(?:\?.*)?$/, async route => {
    const request = route.request();
    const url = new URL(request.url());
    if (request.method() === "GET") {
      state.modelReads += 1;
      if (state.failNextModels) {
        state.failNextModels = false;
        await route.fulfill({ status: 400, json: { succeeded: false, ErrorCode: "models_failed", ErrorMsg: "模型列表读取失败" } });
        return;
      }
      const provider = url.searchParams.get("provider");
      const query = url.searchParams.get("query");
      const enabled = url.searchParams.get("enabled");
      const values = models.filter(row => (!provider || row.provider_code === provider)
        && (!query || row.model_key.includes(query) || row.display_name.includes(query))
        && (enabled === null || row.enabled === (enabled === "true")));
      await route.fulfill({ json: { models: values } });
      return;
    }
    const body = request.method() === "DELETE" ? {} : request.postDataJSON() as Record<string, unknown>;
    writes.push({ path: url.pathname, method: request.method(), body });
    const id = url.pathname.split("/").at(-1)!;
    if (id === "batch") {
      expect(request.method()).toBe("POST");
      const action = String(body.action);
      const ids = body.ids as string[];
      const changed = state.partialBatch ? ids.slice(0, 1) : ids;
      if (action === "delete") models = models.filter(row => !changed.includes(row.id));
      else models = models.map(row => changed.includes(row.id) ? { ...row, enabled: action === "enable" } : row);
      await route.fulfill({ json: { action, updated_ids: action === "delete" ? [] : changed,
        deleted_ids: action === "delete" ? changed : [], errors: state.partialBatch ? ["第二个模型失败"] : [] } });
    } else if (request.method() === "POST" || request.method() === "PATCH") {
      const saved = { ...model(request.method() === "POST" ? "new" : id, body.enabled !== false),
        provider_code: String(body.provider_code), model_key: String(body.model_key), display_name: String(body.display_name),
        match_type: String(body.match_type), match_pattern: String(body.match_pattern),
        match_patterns: body.match_patterns as string[], catalog: body.catalog as Record<string, unknown>,
        capabilities: body.capabilities as Record<string, unknown>, pricing: body.pricing as Record<string, unknown> | null };
      if (request.method() === "POST") models.push(saved);
      else models = models.map(row => row.id === id ? saved : row);
      await route.fulfill({ json: { model: saved } });
    } else {
      expect(request.method()).toBe("DELETE");
      const previous = models.find(row => row.id === id);
      if (previous?.enabled === false) models = models.filter(row => row.id !== id);
      else models = models.map(row => row.id === id ? { ...row, enabled: false } : row);
      await route.fulfill({ json: { model: previous } });
    }
  });
  await page.route(/\/model-catalog\/sync(?:\?.*)?$/, async route => {
    const query = new URL(route.request().url()).searchParams;
    state.syncCalls.push({ mode: query.get("mode"), dryRun: query.get("dryRun") });
    if (state.syncGate) await state.syncGate;
    const overwrite = query.get("mode") === "overwrite";
    if (overwrite && query.get("dryRun") === "false") models = models.map(row => row.id === "one" ? { ...row, display_name: "Overwritten model" } : row);
    await route.fulfill({ json: { dry_run: query.get("dryRun") === "true",
      providers: { created: 0, unchanged: 2 }, models: { created: overwrite || state.syncNoNew ? 0 : 1 },
      created_model_keys: overwrite || state.syncNoNew ? [] : ["remote-model"],
      overwritten_model_keys: overwrite ? ["model-one"] : [] } });
  });
  await page.route(/\/model-catalog\/import(?:\?.*)?$/, async route => {
    state.importCalls += 1;
    const dryRun = new URL(route.request().url()).searchParams.get("dryRun");
    const document = route.request().postDataJSON() as Record<string, unknown>;
    state.imported.push({ dryRun, document });
    if (dryRun === "false") models.push(model("remote"));
    await route.fulfill({ json: { dry_run: dryRun === "true", providers: { created: 0 }, models: { created: 1 } } });
  });
  await page.route(/\/model-catalog\/export(?:\?.*)?$/, async route => {
    await route.fulfill({ json: { type: "model_catalog", version: 2, providers, models } });
  });
  await login(page);
  await gotoPage(page, findMenuPage("model-catalog"));
  await expect(page.getByText("model-one", { exact: true }).first()).toBeVisible();
  return { state, writes };
}

async function select(page: Page, key: string) {
  const row = page.getByRole("row").filter({ hasText: key });
  await row.getByRole("checkbox").locator("xpath=ancestor::label").click();
  await expect(row.getByRole("checkbox")).toBeChecked();
}

async function providerCommand(page: Page, provider: string, command: string) {
  const trigger = page.getByRole("tab", { name: provider, exact: true }).locator(".provider-tab-label");
  await trigger.hover();
  const id = await trigger.getAttribute("id");
  if (!id) throw new Error("provider dropdown trigger id missing");
  const menu = page.locator(`[role="menu"][aria-labelledby="${id}"]`);
  await expect(menu).toBeVisible();
  await menu.getByRole("menuitem", { name: command, exact: true }).click();
}

test.describe("模型目录提示与命令", () => {
  test("本地文件先预检不写入，确认后刷新并展示完成", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { state } = await setup(page);
    const reads = state.modelReads;
    const choosing = page.waitForEvent("filechooser");
    await page.getByRole("button", { name: "导入", exact: true }).click();
    await page.getByRole("menuitem", { name: "导入本地 json", exact: true }).click();
    await (await choosing).setFiles({ name: "catalog.json", mimeType: "application/json",
      buffer: Buffer.from(JSON.stringify({ type: "model_catalog", version: 2, providers: [], models: [model("remote")] })) });
    const dialog = page.getByRole("dialog", { name: "导入模型目录", exact: true });
    await expect(dialog.getByText("预检通过，等待确认", { exact: true })).toBeVisible();
    expect(state.imported).toHaveLength(1);
    expect(state.imported[0].dryRun).toBe("true");
    expect(state.modelReads).toBe(reads);
    await expect(page.getByText("model-remote", { exact: true })).toHaveCount(0);
    await dialog.getByRole("button", { name: "确认导入", exact: true }).click();
    await expect(dialog.getByText("导入完成", { exact: true })).toBeVisible();
    await expect(page.getByText("model-remote", { exact: true }).first()).toBeVisible();
    expect(state.imported.map(entry => entry.dryRun)).toEqual(["true", "false"]);
    expect(state.imported[1].document).toMatchObject({ type: "model_catalog", version: 2 });
    await dialog.getByRole("button", { name: "完成", exact: true }).click();
    await expect(dialog).toBeHidden();
    expectNoPageIssues(issues);
  });

  test("移动覆盖预检保持显式勾选，确认后才提交并刷新", async ({ page }) => {
    const issues = trackPageIssues(page);
    await page.setViewportSize({ width: 390, height: 844 });
    const { state } = await setup(page);
    await page.getByRole("button", { name: "导入", exact: true }).click();
    await page.getByRole("menuitem", { name: "同步最新模型", exact: true }).click();
    const confirm = page.getByRole("dialog", { name: "同步最新模型", exact: true });
    await confirm.getByRole("checkbox", { name: "覆盖已有模型", exact: true }).locator("xpath=ancestor::label").click();
    await confirm.getByRole("button", { name: "开始同步", exact: true }).click();
    const preview = page.getByRole("dialog", { name: "覆盖已有模型", exact: true });
    await expect(preview.locator(".el-dialog")).toHaveClass(/is-fullscreen/);
    await expect(preview.getByRole("button", { name: "确认导入", exact: true })).toBeDisabled();
    expect(state.syncCalls).toEqual([{ mode: "overwrite", dryRun: "true" }]);
    await preview.getByRole("checkbox", { name: "我已了解本地修改将被覆盖", exact: true }).locator("xpath=ancestor::label").click();
    await preview.getByRole("button", { name: "确认导入", exact: true }).click();
    await expect(preview.getByText("导入完成", { exact: true })).toBeVisible();
    await expect(page.getByText("Overwritten model", { exact: true })).toBeVisible();
    expect(state.syncCalls).toEqual([{ mode: "overwrite", dryRun: "true" }, { mode: "overwrite", dryRun: "false" }]);
    await preview.getByRole("button", { name: "完成", exact: true }).click();
    await expect(preview).toBeHidden();
    expectNoPageIssues(issues);
  });

  test("分页和全选仍作用于原全量数据，翻页/页大小只同步 URL", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { state } = await setup(page, false, 60);
    const reads = state.modelReads;
    await page.locator(".el-table__header-wrapper").getByRole("checkbox").locator("xpath=ancestor::label").click();
    await expect(page.getByRole("button", { name: /^批量启用.*60/ })).toBeVisible();
    await page.getByRole("button", { name: "清空", exact: true }).click();
    await expect(page.getByRole("button", { name: /^批量启用/ })).toHaveCount(0);
    await page.locator(".pagination-wrap .el-pager").getByText("2", { exact: true }).click();
    await expect(page).toHaveURL(/page=2/);
    await expect(page.getByRole("row").filter({ hasText: "model-one" })).toHaveCount(0);
    expect(state.modelReads).toBe(reads);
    await page.locator(".pagination-wrap .el-select").click();
    await page.getByRole("option", { name: "50条/页", exact: true }).click();
    await expect(page).toHaveURL(/pageSize=50/);
    await expect(page.locator(".el-table__body-wrapper tr")).toHaveCount(10);
    expect(state.modelReads).toBe(reads);
    expectNoPageIssues(issues);
  });

  test("跨布局选择、共享编辑器和导入预览保留原展示", async ({ page }) => {
    const issues = trackPageIssues(page);
    await setup(page);
    const phase = process.env.READABILITY_VISUAL_PHASE ?? "after";
    await select(page, "model-one");
    await expect.poll(async () => Math.round((await page.locator(".el-table__body-wrapper tbody tr:first-child td:first-child").boundingBox())?.width ?? 0)).toBe(48);
    await page.mouse.move(0, 0);
    await expect(page.locator(".el-table__body tr.hover-row")).toHaveCount(0);
    await expect(page.locator(".el-table .el-scrollbar__bar.is-horizontal")).toBeHidden();
    await page.screenshot({ path: `../output/playwright/catalog-page-desktop-${phase}.png`, animations: "disabled" });
    await page.getByRole("row").filter({ hasText: "model-one" }).getByRole("button", { name: "编辑", exact: true }).click();
    const editor = page.getByRole("dialog", { name: "编辑模型", exact: true });
    await expect(editor.getByRole("textbox", { name: "模型标识", exact: true })).toHaveValue("model-one");
    await page.screenshot({ path: `../output/playwright/catalog-editor-desktop-${phase}.png`, animations: "disabled" });
    await editor.getByRole("button", { name: "取消", exact: true }).click();
    await expect(editor).toBeHidden();
    await page.setViewportSize({ width: 390, height: 844 });
    const card = page.locator(".model-card").filter({ hasText: "model-one" });
    await expect(card.getByRole("checkbox")).toBeChecked();
    await page.screenshot({ path: `../output/playwright/catalog-page-mobile-${phase}.png`, animations: "disabled" });
    await card.getByRole("button", { name: "编辑", exact: true }).click();
    await expect(editor.locator(".el-dialog")).toHaveClass(/is-fullscreen/);
    await expect(editor.getByRole("textbox", { name: "模型标识", exact: true })).toHaveValue("model-one");
    await page.screenshot({ path: `../output/playwright/catalog-editor-mobile-${phase}.png`, animations: "disabled" });
    await editor.locator(".el-collapse-item__header").click();
    const catalogText = editor.locator(".advanced-collapse textarea");
    await expect(catalogText).toBeVisible();
    const catalogPanel = editor.locator(".advanced-collapse .el-collapse-item__wrap");
    await expect.poll(() => catalogPanel.evaluate(element => element.clientHeight > 0 && element.clientHeight >= element.scrollHeight)).toBe(true);
    await catalogText.scrollIntoViewIfNeeded();
    await page.screenshot({ path: `../output/playwright/catalog-editor-mobile-bottom-${phase}.png`, animations: "disabled" });
    await editor.getByRole("button", { name: "取消", exact: true }).click();
    await expect(editor).toBeHidden();
    await page.setViewportSize({ width: 1440, height: 1000 });
    await expect(page.getByRole("row").filter({ hasText: "model-one" }).getByRole("checkbox")).toBeChecked();
    await page.getByRole("button", { name: "导入", exact: true }).click();
    await page.getByRole("menuitem", { name: "同步最新模型", exact: true }).click();
    const preview = page.getByRole("dialog", { name: "同步最新模型", exact: true });
    await preview.getByRole("button", { name: "开始同步", exact: true }).click();
    await expect(preview.getByText("预检通过，等待确认", { exact: true })).toBeVisible();
    await expect(preview.getByText("remote-model", { exact: true })).toBeVisible();
    await page.screenshot({ path: `../output/playwright/catalog-import-desktop-${phase}.png`, animations: "disabled" });
    await page.setViewportSize({ width: 390, height: 844 });
    await expect(preview.locator(".el-dialog")).toHaveClass(/is-fullscreen/);
    await expect(preview.getByRole("button", { name: "确认导入", exact: true })).toBeEnabled();
    await page.screenshot({ path: `../output/playwright/catalog-import-mobile-${phase}.png`, animations: "disabled" });
    await preview.getByRole("button", { name: "取消", exact: true }).click();
    await expect(preview).toBeHidden();
    expectNoPageIssues(issues);
  });

  test("单条停用和删除保留确认入口与原提示，直接调用原 removeModel", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page, true);
    const row = page.getByRole("row").filter({ hasText: "model-one" });
    await row.getByRole("button", { name: "停用", exact: true }).click();
    const confirmation = page.locator(".el-popconfirm:visible");
    await expect(confirmation).toContainText("停用模型 model-one？");
    await confirmation.getByRole("button", { name: "确定", exact: true }).click();
    await expect(page.getByText("模型已停用", { exact: true })).toHaveCount(1);
    await row.getByRole("button", { name: "删除", exact: true }).click();
    await expect(confirmation).toContainText("删除模型 model-one？删除后不可恢复");
    await confirmation.getByRole("button", { name: "确定", exact: true }).click();
    await expect(page.getByText("模型已删除", { exact: true })).toHaveCount(1);
    await expect(row).toHaveCount(0);
    expect(writes).toHaveLength(2);
    expect(writes.every(write => write.method === "DELETE" && write.path.endsWith("/model-infos/one"))).toBe(true);
    expectNoPageIssues(issues);
  });

  test("批量部分成功只提示一次，原载荷/警告/刷新/清空选择保持", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { state, writes } = await setup(page);
    state.partialBatch = true;
    await select(page, "model-one");
    await select(page, "model-two");
    const reads = state.modelReads;
    await page.getByRole("button", { name: /^批量启用/ }).click();
    await expect(page.getByText("已启用 1 个模型", { exact: true })).toHaveCount(1);
    await expect(page.getByText("第二个模型失败", { exact: true })).toHaveCount(1);
    await expect(page.getByRole("button", { name: /^批量启用/ })).toHaveCount(0);
    await expect.poll(() => state.modelReads).toBeGreaterThan(reads);
    expect(writes.map(write => write.body)).toEqual([{ action: "enable", ids: ["one", "two"] }]);
    await expect(page.getByRole("row").filter({ hasText: "model-one" }).getByText("启用", { exact: true })).toBeVisible();
    expectNoPageIssues(issues);
  });

  test("批量删除确认保留原文案，取消保留选择，确认后只发一次成功", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page);
    await select(page, "model-one");
    await page.getByRole("button", { name: /^批量删除/ }).click();
    const box = page.locator(".el-message-box:visible");
    await expect(box).toContainText("确定删除 1 个模型？删除后不可恢复。");
    await box.getByRole("button", { name: "取消", exact: true }).click();
    await expect(box).toBeHidden();
    expect(writes).toEqual([]);
    await expect(page.getByRole("row").filter({ hasText: "model-one" }).getByRole("checkbox")).toBeChecked();
    await page.getByRole("button", { name: /^批量删除/ }).click();
    await box.getByRole("button", { name: "删除", exact: true }).click();
    await expect(page.getByText("已删除 1 个模型", { exact: true })).toHaveCount(1);
    await expect(page.getByRole("row").filter({ hasText: "model-one" })).toHaveCount(0);
    expect(writes[0].body).toEqual({ action: "delete", ids: ["one"] });
    expectNoPageIssues(issues);
  });

  test("批量删除启用模型仍先警告，不确认或请求", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page, true);
    await select(page, "model-one");
    await select(page, "model-two");
    await page.getByRole("button", { name: /^批量删除/ }).click();
    await expect(page.getByText("批量删除仅支持停用状态模型，其中 1 个启用模型请先停用", { exact: true })).toHaveCount(1);
    expect(writes).toEqual([]);
    await expect(page.locator(".el-message-box:visible")).toHaveCount(0);
    expectNoPageIssues(issues);
  });

  test("新增供应商校验和成功各提示一次，成功关闭并切换新供应商", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page);
    await page.getByRole("button", { name: "新增供应商", exact: true }).click();
    const dialog = page.getByRole("dialog", { name: "新增供应商", exact: true });
    await dialog.getByRole("button", { name: "保存", exact: true }).click();
    await expect(page.getByText("供应商编码不能为空", { exact: true })).toHaveCount(1);
    expect(writes).toEqual([]);
    await dialog.getByRole("textbox", { name: "供应商编码", exact: true }).fill(" custom-ai ");
    await dialog.getByRole("textbox", { name: "显示名称", exact: true }).fill(" Custom AI ");
    await dialog.getByRole("button", { name: "保存", exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByText("供应商已新增", { exact: true })).toHaveCount(1);
    await expect(page.getByRole("tab", { name: "Custom AI", exact: true })).toBeVisible();
    await expect(page).toHaveURL(/provider=custom-ai/);
    expect(writes[0].body).toMatchObject({ code: "custom-ai", name: "Custom AI", enabled: true });
    expectNoPageIssues(issues);
  });

  test("供应商编辑、删除保护与空供应商删除保持原提示和确认", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page);
    await providerCommand(page, "OpenAI", "编辑");
    const dialog = page.getByRole("dialog", { name: "编辑供应商", exact: true });
    await expect(dialog.getByRole("textbox", { name: "供应商编码", exact: true })).toBeDisabled();
    await dialog.getByRole("textbox", { name: "显示名称", exact: true }).fill("OpenAI Updated");
    await dialog.getByRole("button", { name: "保存", exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByText("供应商已更新", { exact: true })).toHaveCount(1);
    await providerCommand(page, "OpenAI Updated", "删除");
    await expect(page.getByText("该供应商下还有 2 个模型，请先删除或迁移模型后再删除供应商", { exact: true })).toHaveCount(1);
    expect(writes.filter(write => write.method === "DELETE")).toEqual([]);
    await providerCommand(page, "Free", "删除");
    const box = page.locator(".el-message-box:visible");
    await expect(box).toContainText('确定删除供应商"Free"？此操作不可恢复。');
    await box.getByRole("button", { name: "删除", exact: true }).click();
    await expect(page.getByText("供应商已删除", { exact: true })).toHaveCount(1);
    await expect(page.getByRole("tab", { name: "Free", exact: true })).toHaveCount(0);
    expect(writes.filter(write => write.method === "DELETE")).toHaveLength(1);
    expectNoPageIssues(issues);
  });

  test("模型成功提示在关闭/刷新后一次发出，非法 Catalog 保留草稿不请求", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { writes } = await setup(page);
    await page.getByRole("button", { name: "新增模型", exact: true }).click();
    const create = page.getByRole("dialog", { name: "新增模型", exact: true });
    await create.getByRole("textbox", { name: "模型标识", exact: true }).fill("new-model");
    await create.getByRole("textbox", { name: "显示名称", exact: true }).fill("New Model");
    await create.getByRole("button", { name: "保存", exact: true }).click();
    await expect(create).toBeHidden();
    await expect(page.getByText("模型信息已保存", { exact: true })).toHaveCount(1);
    await page.getByRole("row").filter({ hasText: "New Model" }).getByRole("button", { name: "编辑", exact: true }).click();
    const edit = page.getByRole("dialog", { name: "编辑模型", exact: true });
    const catalog = edit.locator(".el-collapse-item").filter({ hasText: "Catalog JSON" });
    await catalog.locator(".el-collapse-item__header").click();
    await catalog.getByRole("textbox").fill("[]");
    const count = writes.length;
    await edit.getByRole("button", { name: "保存", exact: true }).click();
    await expect(page.getByText("Catalog JSON 必须是 JSON 对象", { exact: true })).toHaveCount(1);
    await expect(edit).toBeVisible();
    expect(writes).toHaveLength(count);
    expectNoPageIssues(issues);
  });

  test("模型列表失败只报一次且保留选择，重试成功后清空", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { state } = await setup(page);
    await select(page, "model-one");
    state.failNextModels = true;
    await page.getByRole("button", { name: "搜索", exact: true }).click();
    await expect(page.getByText("模型列表读取失败", { exact: true })).toHaveCount(1);
    await expect(page.getByRole("row").filter({ hasText: "model-one" }).getByRole("checkbox")).toBeChecked();
    await page.getByRole("button", { name: "搜索", exact: true }).click();
    await expect(page.getByRole("button", { name: /^批量启用/ })).toHaveCount(0);
    expect(issues.pageErrors).toEqual([]);
    expect(issues.consoleErrors).toEqual(["Failed to load resource: the server responded with a status of 400 (Bad Request)"]);
  });

  test("坏文件、同步无新增和忙关闭只提示一次，导出仍产生原 JSON", async ({ page }) => {
    const issues = trackPageIssues(page);
    const { state } = await setup(page);
    const choosing = page.waitForEvent("filechooser");
    await page.getByRole("button", { name: "导入", exact: true }).click();
    await page.getByRole("menuitem", { name: "导入本地 json", exact: true }).click();
    const chooser = await choosing;
    await chooser.setFiles({ name: "bad.json", mimeType: "application/json", buffer: Buffer.from("{") });
    await expect(page.getByText("文件不是合法 JSON", { exact: true })).toHaveCount(1);
    await expect(page.locator('input[type="file"]')).toHaveValue("");
    await expect(page.locator('input[type="file"]')).toBeHidden();
    expect(state.importCalls).toBe(0);
    state.syncNoNew = true;
    await page.getByRole("button", { name: "导入", exact: true }).click();
    await page.getByRole("menuitem", { name: "同步最新模型", exact: true }).click();
    const dialog = page.getByRole("dialog", { name: "同步最新模型", exact: true });
    await dialog.getByRole("button", { name: "开始同步", exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByText("没有新模型，已是最新", { exact: true })).toHaveCount(1);
    state.syncNoNew = false;
    let release!: () => void;
    state.syncGate = new Promise<void>(resolve => { release = resolve; });
    try {
      await page.getByRole("button", { name: "导入", exact: true }).click();
      await page.getByRole("menuitem", { name: "同步最新模型", exact: true }).click();
      await dialog.getByRole("button", { name: "开始同步", exact: true }).click();
      await expect.poll(() => state.syncCalls.length).toBe(2);
      await dialog.getByRole("button", { name: "关闭此对话框", exact: true }).click();
      await expect(page.getByText("正在处理中，请稍候", { exact: true })).toHaveCount(1);
      await expect(dialog).toBeVisible();
      release();
      await expect(dialog.getByText("预检通过，等待确认", { exact: true })).toBeVisible();
      await dialog.getByRole("button", { name: "取消", exact: true }).click();
      await expect(dialog).toBeHidden();
    } finally {
      release();
      state.syncGate = null;
    }
    const downloading = page.waitForEvent("download");
    await page.getByRole("button", { name: "导出", exact: true }).click();
    const download = await downloading;
    expect(download.suggestedFilename()).toMatch(/^model-catalog-\d+\.json$/);
    expect(await download.failure()).toBeNull();
    const stream = await download.createReadStream();
    if (!stream) throw new Error("download stream unavailable");
    const chunks: Buffer[] = [];
    for await (const chunk of stream) chunks.push(Buffer.from(chunk));
    const document = JSON.parse(Buffer.concat(chunks).toString("utf8"));
    expect(document).toMatchObject({ type: "model_catalog", version: 2 });
    expect(document.models).toHaveLength(2);
    expectNoPageIssues(issues);
  });
});

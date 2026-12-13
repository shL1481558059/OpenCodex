import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ref } from "vue";
import { flushPromises } from "@vue/test-utils";
import type { Channel, ChannelSavePayload } from "../api/channels";
import { defaultChannel } from "../state/channelDraft";
import { useChannelEditor } from "./useChannelEditor";

// 测试只建模确认的完成/拒绝，不依赖库声明中 Action 与输入数据的交叉类型。
const confirm = vi.hoisted(() => vi.fn<(...args: unknown[]) => Promise<unknown>>());
vi.mock("element-plus/es/components/message-box/index.mjs", () => ({
  ElMessageBox: { confirm },
}));
beforeEach(() => confirm.mockReset().mockResolvedValue("confirm"));
afterEach(() => vi.restoreAllMocks());

function channel(overrides: Partial<Channel> = {}): Channel {
  return {
    ...defaultChannel(7), id: "primary", name: "主渠道", baseurl: "https://example.com/v1", apikey: "mock-key",
    active_requests: 0, health_status: "closed", ...overrides,
  };
}

function createEditor() {
  const channels = ref([channel()]);
  const persist = vi.fn(async (_payload: ChannelSavePayload, _method: "POST" | "PUT") => {});
  return { channels, persist, editor: useChannelEditor({ channels, persist }) };
}

describe("useChannelEditor", () => {
  it("初始化不打开、不脏、不持久化", () => {
    const { editor, persist } = createEditor();
    expect(editor.draft).toEqual(defaultChannel());
    expect(editor.visible.value).toBe(false);
    expect(editor.dirty.value).toBe(false);
    expect(persist).not.toHaveBeenCalled();
  });

  it("新建读取当前列表的下一优先级，归一化后不脏", () => {
    const { editor, channels } = createEditor();
    channels.value.push(channel({ id: "second", priority: 11 }));
    editor.open();
    expect(editor.draft.priority).toBe(12);
    expect(editor.editingIndex.value).toBe(-1);
    expect(editor.visible.value).toBe(true);
    expect(editor.dirty.value).toBe(false);
  });

  it("编辑保持身份/索引/请求头与图片契约，不修改来源", () => {
    const { editor } = createEditor();
    const source = channel({ type: "images", retry_count: 3, headers: { "X-Test": "value" }, compat: { images_api_dialect: "xai" } });
    editor.open(source, 2);
    expect(editor.draft.id).toBe("primary");
    expect(editor.editingIndex.value).toBe(2);
    expect(editor.draft.retry_count).toBe(0);
    expect(editor.compatTexts.images_api_dialect).toBe("xai");
    expect(JSON.parse(editor.headersText.value)).toEqual({ "X-Test": "value" });
    expect(editor.dirty.value).toBe(false);
    expect(source.retry_count).toBe(3);
  });

  it("重新打开使用同一草稿对象，替换原字段并重建快照", () => {
    const { editor } = createEditor();
    const draft = editor.draft;
    const compat = editor.compatTexts;
    editor.open(channel());
    editor.draft.name = "修改";
    editor.open(channel({ id: "second", name: "第二渠道" }), 1);
    expect(editor.draft).toBe(draft);
    expect(editor.compatTexts).toBe(compat);
    expect(editor.draft.name).toBe("第二渠道");
    expect(editor.dirty.value).toBe(false);
  });

  it("字段/compat/headers 参与 dirty，关闭重建快照而不增加可见性门控", () => {
    const { editor } = createEditor();
    editor.open(channel());
    editor.headersText.value = "{} ";
    expect(editor.dirty.value).toBe(true);
    editor.headersText.value = "{}";
    expect(editor.dirty.value).toBe(false);
    editor.compatTexts.preserve_thinking_history = true;
    expect(editor.dirty.value).toBe(true);
    editor.close();
    expect(editor.visible.value).toBe(false);
    expect(editor.dirty.value).toBe(false);
    editor.draft.name = "关闭后修改";
    expect(editor.dirty.value).toBe(true);
  });

  it("类型变化在原草稿上应用契约", () => {
    const { editor } = createEditor();
    editor.open(channel());
    editor.draft.type = "images";
    editor.handleTypeChange();
    expect(editor.draft.retry_count).toBe(0);
    expect(editor.compatTexts.images_api_dialect).toBe("openai");
    expect(editor.dirty.value).toBe(true);
  });

  it("校验保持原文案，不提前构建或持久化", () => {
    const { editor, persist } = createEditor();
    editor.open();
    expect(editor.validate()).toBe("请填写渠道名称");
    Object.assign(editor.draft, { name: "新渠道", baseurl: "https://example.com", apikey: "mock-key" });
    expect(editor.validate()).toBeNull();
    expect(persist).not.toHaveBeenCalled();
  });

  it("POST 持久化完成前不关闭，成功后关闭并重建快照", async () => {
    const { editor, persist } = createEditor();
    let release!: () => void;
    const pending = new Promise<void>(resolve => { release = resolve; });
    persist.mockImplementation(() => pending);
    editor.open();
    Object.assign(editor.draft, { name: "New Channel", baseurl: "https://example.com", apikey: "mock-key" });
    const saving = editor.save();
    expect(persist).toHaveBeenCalledOnce();
    expect(persist.mock.calls[0][1]).toBe("POST");
    expect(persist.mock.calls[0][0].id).toMatch(/^new-channel-/);
    expect(editor.visible.value).toBe(true);
    expect(editor.dirty.value).toBe(true);
    release();
    await saving;
    expect(editor.visible.value).toBe(false);
    expect(editor.dirty.value).toBe(false);
  });

  it("保存期间阻止关闭，旧保存完成不关闭后来打开的草稿", async () => {
    const { editor, persist } = createEditor();
    let release!: () => void;
    const pending = new Promise<void>(resolve => { release = resolve; });
    persist.mockImplementation(() => pending);
    editor.open(channel());
    editor.draft.name = "第一个草稿";
    const saving = editor.save();
    const done = vi.fn();

    editor.beforeClose(done);
    await editor.requestClose();
    expect(confirm).not.toHaveBeenCalled();
    expect(done).not.toHaveBeenCalled();
    expect(editor.visible.value).toBe(true);

    editor.open(channel({ id: "second", name: "第二个草稿" }), 1);
    release();
    await saving;
    expect(editor.visible.value).toBe(true);
    expect(editor.draft.name).toBe("第二个草稿");
  });

  it("迟到的放弃确认不能关闭后来打开的草稿", async () => {
    const { editor } = createEditor();
    editor.open(channel());
    editor.draft.name = "第一个草稿";
    let release!: (value: string) => void;
    confirm.mockReturnValueOnce(new Promise<string>(resolve => { release = resolve; }));
    const done = vi.fn();

    editor.beforeClose(done);
    editor.open(channel({ id: "second", name: "第二个草稿" }), 1);
    release("confirm");
    await flushPromises();

    expect(editor.visible.value).toBe(true);
    expect(editor.draft.name).toBe("第二个草稿");
    expect(done).not.toHaveBeenCalled();
  });

  it("编辑仍使用 PUT 和原 ID", async () => {
    const { editor, persist } = createEditor();
    editor.open(channel(), 0);
    editor.draft.name = "编辑";
    await editor.save();
    expect(persist.mock.calls[0][1]).toBe("PUT");
    expect(persist.mock.calls[0][0]).toMatchObject({ id: "primary", name: "编辑" });
  });

  it("构建错误原样抛出，不持久化或关闭", async () => {
    const { editor, persist } = createEditor();
    editor.open(channel(), 0);
    editor.headersText.value = "[]";
    await expect(editor.save()).rejects.toThrow("请求头必须是 JSON 对象");
    expect(persist).not.toHaveBeenCalled();
    expect(editor.visible.value).toBe(true);
    expect(editor.dirty.value).toBe(true);
  });

  it("持久化失败保持草稿与索引，原错误传播，之后可重试", async () => {
    const { editor, persist } = createEditor();
    const error = new Error("write failed");
    persist.mockRejectedValueOnce(error);
    editor.open(channel(), 0);
    editor.draft.name = "修改";
    await expect(editor.save()).rejects.toBe(error);
    expect(editor.visible.value).toBe(true);
    expect(editor.editingIndex.value).toBe(0);
    expect(editor.draft.name).toBe("修改");
    await editor.save();
    expect(editor.visible.value).toBe(false);
  });

  it("干净关闭不提示，脏时取消保持，确认放弃后关闭", async () => {
    const { editor } = createEditor();
    editor.open(channel());
    await editor.requestClose();
    expect(confirm).not.toHaveBeenCalled();
    editor.open(channel());
    editor.draft.name = "修改";
    confirm.mockRejectedValueOnce("cancel");
    await editor.requestClose();
    expect(editor.visible.value).toBe(true);
    expect(editor.draft.name).toBe("修改");
    await editor.requestClose();
    expect(editor.visible.value).toBe(false);
    expect(editor.dirty.value).toBe(false);
  });

  it("before-close 干净时同步关闭，脏时等待确认再 done", async () => {
    const { editor } = createEditor();
    editor.open(channel());
    const done = vi.fn(() => expect(editor.visible.value).toBe(false));
    editor.beforeClose(done);
    expect(done).toHaveBeenCalledOnce();
    editor.open(channel());
    editor.draft.name = "修改";
    let release!: () => void;
    confirm.mockReturnValueOnce(new Promise<string>(resolve => {
      release = () => resolve("confirm");
    }));
    done.mockClear();
    editor.beforeClose(done);
    expect(done).not.toHaveBeenCalled();
    expect(editor.visible.value).toBe(true);
    release();
    await flushPromises();
    expect(done).toHaveBeenCalledOnce();
  });

  it("复制沿原 JSON 深复制与时间 ID，作为新建打开", () => {
    const { editor } = createEditor();
    vi.spyOn(Date, "now").mockReturnValue(1234);
    const source = channel({ headers: { "X-Test": "original" }, models: [{ model: "m", upstream_model: "u" }] });
    editor.copy(source);
    expect(editor.draft.id).toBe("primary-copy-1234");
    expect(editor.editingIndex.value).toBe(-1);
    expect(editor.dirty.value).toBe(false);
    editor.draft.headers["X-Test"] = "changed";
    editor.draft.models[0].model = "changed";
    expect(source.headers["X-Test"]).toBe("original");
    expect(source.models[0].model).toBe("m");
  });
});

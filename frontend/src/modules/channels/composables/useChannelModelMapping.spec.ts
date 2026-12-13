import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises } from "@vue/test-utils";
import { reactive, ref } from "vue";
import { defaultChannel } from "../state/channelDraft";
import { useChannelEditor } from "./useChannelEditor";
import { useChannelModelMapping } from "./useChannelModelMapping";

const confirm = vi.hoisted(() => vi.fn<(...args: unknown[]) => Promise<unknown>>());
vi.mock("element-plus/es/components/message-box/index.mjs", () => ({ ElMessageBox: { confirm } }));
beforeEach(() => confirm.mockReset().mockResolvedValue("confirm"));
afterEach(() => vi.restoreAllMocks());

function createMapping() {
  const draft = reactive({
    ...defaultChannel(), models: [{ model: "mapped", upstream_model: "upstream" }],
  });
  const onInvalidLine = vi.fn();
  const mapping = useChannelModelMapping({ draft, onInvalidLine });
  return { draft, onInvalidLine, mapping };
}

describe("useChannelModelMapping", () => {
  it("打开预填原模型，空请求模型过滤，上游缺失沿原回落，本身不脏", () => {
    const { draft, mapping } = createMapping();
    draft.models.push({ model: "same", upstream_model: "" }, { model: "", upstream_model: "ignored" });
    mapping.open();
    expect(mapping.text.value).toBe("mapped,upstream\nsame,same");
    expect(mapping.visible.value).toBe(true);
    expect(mapping.dirty.value).toBe(false);
  });

  it("只有打开时文本快照的变化算脏，关闭清空快照而非文本", () => {
    const { mapping } = createMapping();
    mapping.open();
    mapping.text.value = "changed,upstream";
    expect(mapping.dirty.value).toBe(true);
    mapping.text.value = "mapped,upstream";
    expect(mapping.dirty.value).toBe(false);
    mapping.close();
    mapping.text.value = "closed,changed";
    expect(mapping.visible.value).toBe(false);
    expect(mapping.dirty.value).toBe(false);
  });

  it("首个逗号分隔、空上游回落，错误行提示先于替换与关闭", () => {
    const { draft, mapping, onInvalidLine } = createMapping();
    const previous = draft.models;
    mapping.open();
    mapping.text.value = " request , upstream,with,comma \n bad \n ,ignored\nsame,\n\n";
    onInvalidLine.mockImplementation(line => {
      expect(line).toBe("bad");
      expect(draft.models).toBe(previous);
      expect(mapping.visible.value).toBe(true);
    });
    expect(mapping.apply()).toBe(2);
    expect(onInvalidLine).toHaveBeenCalledOnce();
    expect(draft.models).toEqual([
      { model: "request", upstream_model: "upstream,with,comma" },
      { model: "same", upstream_model: "same" },
    ]);
    expect(draft.models).not.toBe(previous);
    expect(mapping.visible.value).toBe(false);
    expect(mapping.dirty.value).toBe(false);
  });

  it("无有效行仍替换为空数组并关闭，不新增拒绝或兜底", () => {
    const { draft, mapping, onInvalidLine } = createMapping();
    mapping.open();
    mapping.text.value = "bad\nbad2\n,ignored\n ";
    expect(mapping.apply()).toBe(0);
    expect(onInvalidLine.mock.calls).toEqual([["bad"], ["bad2"]]);
    expect(draft.models).toEqual([]);
    expect(mapping.visible.value).toBe(false);
  });

  it("警告回调抛错沿原路径传播，不提前替换草稿", () => {
    const { draft, mapping, onInvalidLine } = createMapping();
    const error = new Error("message failed");
    onInvalidLine.mockImplementation(() => { throw error; });
    mapping.open();
    mapping.text.value = "new,new\nbad";
    expect(() => mapping.apply()).toThrow(error);
    expect(draft.models).toEqual([{ model: "mapped", upstream_model: "upstream" }]);
    expect(mapping.visible.value).toBe(true);
  });

  it("重新打开读取当前模型数组并重建文本快照", () => {
    const { draft, mapping } = createMapping();
    mapping.open();
    mapping.text.value = "changed,changed";
    draft.models = [{ model: "current", upstream_model: "current-upstream" }];
    mapping.open();
    expect(mapping.text.value).toBe("current,current-upstream");
    expect(mapping.dirty.value).toBe(false);
  });

  it("取消脏文本保留编辑，确认放弃后关闭，不修改模型数组", async () => {
    const { draft, mapping } = createMapping();
    mapping.open();
    await mapping.requestClose();
    expect(confirm).not.toHaveBeenCalled();
    mapping.open();
    mapping.text.value = "changed,changed";
    confirm.mockRejectedValueOnce("cancel");
    await mapping.requestClose();
    expect(mapping.visible.value).toBe(true);
    await mapping.requestClose();
    expect(mapping.visible.value).toBe(false);
    expect(draft.models).toEqual([{ model: "mapped", upstream_model: "upstream" }]);
  });

  it("before-close 干净同步、脏时等待确认再 done", async () => {
    const { mapping } = createMapping();
    mapping.open();
    const done = vi.fn(() => expect(mapping.visible.value).toBe(false));
    mapping.beforeClose(done);
    expect(done).toHaveBeenCalledOnce();
    mapping.open();
    mapping.text.value = "changed,changed";
    let release!: () => void;
    confirm.mockReturnValueOnce(new Promise<string>(resolve => { release = () => resolve("confirm"); }));
    done.mockClear();
    mapping.beforeClose(done);
    expect(done).not.toHaveBeenCalled();
    release();
    await flushPromises();
    expect(done).toHaveBeenCalledOnce();
  });

  it("应用关闭文本弹窗，但原编辑器的真实模型变化仍为脏", () => {
    const editor = useChannelEditor({ channels: ref([]), persist: vi.fn(async () => {}) });
    editor.open();
    const mapping = useChannelModelMapping({ draft: editor.draft, onInvalidLine: vi.fn() });
    mapping.open();
    mapping.text.value = "new,new-upstream";
    expect(mapping.apply()).toBe(1);
    expect(mapping.dirty.value).toBe(false);
    expect(editor.dirty.value).toBe(true);
  });
});

/* eslint-disable vue/one-component-per-file -- 测试中需要多个最小宿主/路由组件以验证路由守卫 */
import { describe, expect, it, vi, beforeEach } from "vitest";
import { defineComponent, h } from "vue";
import { mount, flushPromises } from "@vue/test-utils";
import { createMemoryHistory, createRouter, RouterView } from "vue-router";

const messageBox = vi.hoisted(() => ({ confirm: vi.fn() }));
vi.mock("element-plus/es/components/message-box/index.mjs", () => ({ ElMessageBox: messageBox }));

import {
  confirmDiscardAllUnsavedChanges,
  confirmDiscardDraft,
  bindDirtyBeforeClose,
  hasUnsavedChanges,
  useUnsavedChanges,
} from "./useUnsavedChanges";

const Blank = defineComponent({ template: "<div />" });
const Host = defineComponent({ setup: () => () => h(RouterView) });

function buildGuardedComponent(confirm: (message: string) => boolean | Promise<boolean>) {
  return defineComponent({
    props: { dirty: { type: Boolean, default: false } },
    setup(props) {
      useUnsavedChanges({ isDirty: () => props.dirty, confirm });
      return () => h("div", { class: "guarded" });
    },
  });
}

async function mountGuarded(dirty: boolean, confirm: (message: string) => boolean | Promise<boolean>) {
  const Guarded = buildGuardedComponent(confirm);
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: "/guarded", component: Guarded, props: { dirty } },
      { path: "/other", component: Blank },
      { path: "/login", component: Blank, meta: { public: true } },
    ],
  });
  await router.push("/guarded");
  const wrapper = mount(Host, { global: { plugins: [router] } });
  await flushPromises();
  return { router, wrapper };
}

beforeEach(() => {
  messageBox.confirm.mockReset();
});

describe("useUnsavedChanges", () => {
  it("关闭绑定在干净状态同步 close 然后 done", () => {
    const order: string[] = [];
    const beforeClose = bindDirtyBeforeClose(() => false, () => order.push("close"));
    beforeClose(() => order.push("done"));
    expect(order).toEqual(["close", "done"]);
    expect(messageBox.confirm).not.toHaveBeenCalled();
  });

  it("关闭绑定等待确认后按原顺序 close 和 done", async () => {
    let resolve!: () => void;
    messageBox.confirm.mockReturnValueOnce(new Promise<void>((done) => { resolve = done; }));
    const order: string[] = [];
    const beforeClose = bindDirtyBeforeClose(() => true, () => order.push("close"));
    beforeClose(() => order.push("done"));
    expect(order).toEqual([]);
    resolve();
    await flushPromises();
    expect(order).toEqual(["close", "done"]);
    expect(messageBox.confirm).toHaveBeenCalledTimes(1);
  });

  it("关闭绑定取消确认不关闭也不调用 done", async () => {
    messageBox.confirm.mockRejectedValueOnce(new Error("cancel"));
    const close = vi.fn();
    const done = vi.fn();
    bindDirtyBeforeClose(() => true, close)(done);
    await flushPromises();
    expect(close).not.toHaveBeenCalled();
    expect(done).not.toHaveBeenCalled();
  });

  it("关闭绑定调用时读取当前脏状态，不在绑定时缓存", () => {
    let dirty = true;
    const close = vi.fn();
    const done = vi.fn();
    const beforeClose = bindDirtyBeforeClose(() => dirty, close);
    dirty = false;
    beforeClose(done);
    expect(close).toHaveBeenCalledTimes(1);
    expect(done).toHaveBeenCalledTimes(1);
    expect(messageBox.confirm).not.toHaveBeenCalled();
  });

  it("放弃草稿确认保留原文案、按钮与警告类型", async () => {
    messageBox.confirm.mockResolvedValueOnce(undefined);
    await expect(confirmDiscardDraft()).resolves.toBe(true);
    expect(messageBox.confirm).toHaveBeenCalledExactlyOnceWith("放弃未保存的修改？", "未保存的修改", {
      confirmButtonText: "放弃",
      cancelButtonText: "继续编辑",
      type: "warning",
    });
  });

  it("放弃草稿取消或关闭确认不允许继续", async () => {
    messageBox.confirm.mockRejectedValueOnce(new Error("cancel"));
    await expect(confirmDiscardDraft()).resolves.toBe(false);
    messageBox.confirm.mockImplementationOnce(() => { throw new Error("close"); });
    await expect(confirmDiscardDraft()).resolves.toBe(false);
    expect(messageBox.confirm).toHaveBeenCalledTimes(2);
  });

  it("脏状态下取消确认会阻止路由离开", async () => {
    const confirm = vi.fn(() => false);
    const { router, wrapper } = await mountGuarded(true, confirm);

    await router.push("/other");
    await flushPromises();

    expect(confirm).toHaveBeenCalledTimes(1);
    expect(router.currentRoute.value.path).toBe("/guarded");
    wrapper.unmount();
  });

  it("脏状态下确认离开则放行", async () => {
    const confirm = vi.fn(() => true);
    const { router, wrapper } = await mountGuarded(true, confirm);

    await router.push("/other");
    await flushPromises();

    expect(confirm).toHaveBeenCalledTimes(1);
    expect(router.currentRoute.value.path).toBe("/other");
    wrapper.unmount();
  });

  it("脏状态下导航到公开路由（登录）必须放行，不能困住已失效页面", async () => {
    const confirm = vi.fn(() => false);
    const { router, wrapper } = await mountGuarded(true, confirm);

    await router.push("/login");
    await flushPromises();

    expect(confirm).not.toHaveBeenCalled();
    expect(router.currentRoute.value.path).toBe("/login");
    wrapper.unmount();
  });

  it("干净状态下不弹确认直接离开", async () => {
    const confirm = vi.fn(() => true);
    const { router, wrapper } = await mountGuarded(false, confirm);

    await router.push("/other");
    await flushPromises();

    expect(confirm).not.toHaveBeenCalled();
    expect(router.currentRoute.value.path).toBe("/other");
    wrapper.unmount();
  });

  it("脏状态下 beforeunload 被阻止，卸载后移除监听", async () => {
    const { wrapper } = await mountGuarded(true, () => true);
    const event = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(true);

    wrapper.unmount();
    await flushPromises();
    const after = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(after);
    expect(after.defaultPrevented).toBe(false);
  });

  it("全局注册表：注销等动作前可检测并确认未保存修改", async () => {
    expect(hasUnsavedChanges()).toBe(false);
    const { wrapper } = await mountGuarded(true, () => true);
    expect(hasUnsavedChanges()).toBe(true);

    messageBox.confirm.mockRejectedValueOnce(new Error("cancel"));
    await expect(confirmDiscardAllUnsavedChanges()).resolves.toBe(false);

    messageBox.confirm.mockResolvedValueOnce(undefined);
    await expect(confirmDiscardAllUnsavedChanges()).resolves.toBe(true);

    wrapper.unmount();
    await flushPromises();
    expect(hasUnsavedChanges()).toBe(false);
    await expect(confirmDiscardAllUnsavedChanges()).resolves.toBe(true);
  });
});

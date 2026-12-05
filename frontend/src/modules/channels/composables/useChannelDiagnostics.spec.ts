import { describe, expect, it } from "vitest";
import { effectScope, nextTick } from "vue";
import {
  useChannelBulkDiagnostics,
  useChannelDiagnostics,
  type ChannelTestStreamFn
} from "./useChannelDiagnostics";
import type { Channel } from "../api/channels";

function channel(id: string, models: string[] = ["m1"]): Channel {
  return {
    owner_username: "alice",
    id,
    name: id,
    group_name: "",
    type: "chat",
    baseurl: "https://example.com",
    apikey: "key",
    auth_mode: "config",
    headers: {},
    timeout_seconds: 120,
    circuit_break_duration_seconds: 0,
    retry_count: 3,
    priority: 0,
    capacity: 3,
    active_requests: 0,
    compat: {},
    models: models.map((model) => ({ model, upstream_model: model })),
    enabled: true,
    health_status: "healthy"
  };
}

/** 可控的假流：手动决定何时回调/结束/抛错，并记录收到的 signal。 */
function createControlledStream() {
  const calls: Array<{
    payload: unknown;
    emit: (event: unknown) => void;
    resolve: () => void;
    reject: (error: unknown) => void;
    signal?: AbortSignal;
  }> = [];

  const stream: ChannelTestStreamFn = (payload, onEvent, options) => {
    return new Promise<void>((resolve, reject) => {
      calls.push({
        payload,
        emit: (event) => onEvent(event as never),
        resolve,
        reject,
        signal: options?.signal
      });
      options?.signal?.addEventListener("abort", () => {
        reject(new DOMException("aborted", "AbortError"));
      });
    });
  };

  return { stream, calls };
}

describe("useChannelDiagnostics", () => {
  it("请求携带 AbortSignal（P1）", async () => {
    const { stream, calls } = createControlledStream();
    const diagnostics = useChannelDiagnostics({ stream, now: () => 0 });
    void diagnostics.run({ channel_id: "c1" });
    await nextTick();

    expect(calls).toHaveLength(1);
    expect(calls[0].signal).toBeInstanceOf(AbortSignal);
    expect(calls[0].signal?.aborted).toBe(false);
  });

  it("流事件写入结果并收尾", async () => {
    const { stream, calls } = createControlledStream();
    let clock = 0;
    const diagnostics = useChannelDiagnostics({ stream, now: () => clock });
    const running = diagnostics.run({ channel_id: "c1" });
    await nextTick();

    calls[0].emit({ event: "message", data: { type: "response.output_text.delta", delta: "你" } });
    clock = 120;
    calls[0].resolve();
    await running;

    expect(diagnostics.result.value?.response.output_text).toBe("你");
    expect(diagnostics.result.value?.duration_ms).toBe(120);
    expect(diagnostics.loading.value).toBe(false);
  });

  it("cancel() 中止在途请求并推进代次，迟到的旧事件不写回", async () => {
    const { stream, calls } = createControlledStream();
    const diagnostics = useChannelDiagnostics({ stream, now: () => 0 });
    void diagnostics.run({ channel_id: "c1" });
    await nextTick();
    const firstSignal = calls[0].signal;

    diagnostics.cancel();
    expect(firstSignal?.aborted).toBe(true);
    expect(diagnostics.loading.value).toBe(false);

    // 取消后到达的事件不应改动结果
    calls[0].emit({ event: "message", data: { type: "response.output_text.delta", delta: "旧" } });
    await nextTick();
    expect(diagnostics.result.value?.response.output_text).toBe("");
  });

  it("切换测试对象：新一次 run 取消上一次并只应用新结果", async () => {
    const { stream, calls } = createControlledStream();
    const diagnostics = useChannelDiagnostics({ stream, now: () => 0 });
    void diagnostics.run({ channel_id: "c1" });
    await nextTick();
    void diagnostics.run({ channel_id: "c2" });
    await nextTick();

    expect(calls).toHaveLength(2);
    expect(calls[0].signal?.aborted).toBe(true);
    expect(calls[1].signal?.aborted).toBe(false);

    // 旧流迟到事件被代次守卫丢弃
    calls[0].emit({ event: "message", data: { type: "response.output_text.delta", delta: "旧" } });
    calls[1].emit({ event: "message", data: { type: "response.output_text.delta", delta: "新" } });
    await nextTick();
    expect(diagnostics.result.value?.response.output_text).toBe("新");
  });

  it("非取消错误写入失败结果；取消错误不写结果", async () => {
    const { stream, calls } = createControlledStream();
    const diagnostics = useChannelDiagnostics({ stream, now: () => 0 });
    void diagnostics.run({ channel_id: "c1" });
    await nextTick();
    calls[0].reject(new Error("上游请求失败"));
    await nextTick();

    expect(diagnostics.result.value?.phase).toBe("error");
    expect(diagnostics.result.value?.error).toBe("上游请求失败");
  });

  it("reset() 清空结果并取消在途请求（打开新测试对象）", async () => {
    const { stream, calls } = createControlledStream();
    const diagnostics = useChannelDiagnostics({ stream, now: () => 0 });
    void diagnostics.run({ channel_id: "c1" });
    await nextTick();

    diagnostics.reset();
    expect(calls[0].signal?.aborted).toBe(true);
    expect(diagnostics.result.value).toBeNull();
  });

  it("作用域销毁时取消在途请求", async () => {
    const { stream, calls } = createControlledStream();
    const scope = effectScope();
    const diagnostics = scope.run(() => useChannelDiagnostics({ stream, now: () => 0 }))!;
    void diagnostics.run({ channel_id: "c1" });
    await nextTick();

    scope.stop();
    expect(calls[0].signal?.aborted).toBe(true);
  });
});

describe("useChannelBulkDiagnostics", () => {
  it("按并发数运行并按行记录结果", async () => {
    const { stream, calls } = createControlledStream();
    const bulk = useChannelBulkDiagnostics({ stream, now: () => 0 });
    bulk.open([channel("c1"), channel("c2")]);
    bulk.form.concurrency = 2;
    const running = bulk.run();
    await nextTick();
    await nextTick();

    expect(calls).toHaveLength(2);
    for (const call of calls) {
      call.emit({ event: "message", data: { type: "response.output_text.delta", delta: "ok" } });
      call.resolve();
    }
    await running;

    expect(bulk.rows.value.map((row) => row.status)).toEqual(["success", "success"]);
    expect(bulk.summary.value.success).toBe(2);
    expect(bulk.running.value).toBe(false);
  });

  it("cancel() 中止在途请求并把未完成行标记为取消", async () => {
    const { stream, calls } = createControlledStream();
    const bulk = useChannelBulkDiagnostics({ stream, now: () => 0 });
    bulk.open([channel("c1"), channel("c2")]);
    bulk.form.concurrency = 1;
    const running = bulk.run();
    await nextTick();
    await nextTick();

    expect(calls).toHaveLength(1);
    bulk.cancel();
    await running;

    expect(calls[0].signal?.aborted).toBe(true);
    expect(bulk.rows.value.map((row) => row.status)).toEqual(["cancelled", "cancelled"]);
    expect(bulk.running.value).toBe(false);
  });

  it("close() 运行中先取消再隐藏", async () => {
    const { stream } = createControlledStream();
    const bulk = useChannelBulkDiagnostics({ stream, now: () => 0 });
    bulk.open([channel("c1")]);
    const running = bulk.run();
    await nextTick();
    await nextTick();

    bulk.close();
    await running;
    expect(bulk.visible.value).toBe(false);
    expect(bulk.rows.value[0].status).toBe("cancelled");
  });

  it("缺少模型映射的行不发起请求并标记失败", async () => {
    const { stream, calls } = createControlledStream();
    const bulk = useChannelBulkDiagnostics({ stream, now: () => 0 });
    bulk.open([channel("c1", []), channel("c2")]);
    const running = bulk.run();
    await nextTick();

    expect(calls).toHaveLength(1);
    calls[0].emit({ event: "message", data: { type: "response.completed", response: { output_text: "ok" } } });
    calls[0].resolve();
    await running;

    expect(bulk.rows.value[0].status).toBe("error");
    expect(bulk.rows.value[0].result.error).toBe("缺少模型映射");
    expect(bulk.rows.value[1].status).toBe("success");
  });
});

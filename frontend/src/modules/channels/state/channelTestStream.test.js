import test from "node:test";
import assert from "node:assert/strict";
import { consumeSseBuffer, parseSseChunk } from "./channelTestStream.js";
import {
  applyChannelTestStreamEvent,
  createChannelTestState,
  finalizeChannelTestResult
} from "./channelTestState.js";

test("多个事件在一个 chunk 里到达", () => {
  const collected = [];
  const remaining = consumeSseBuffer(
    [
      'event: message',
      'data: {"type":"response.output_text.delta","delta":"你"}',
      "",
      "",
      'event: message',
      'data: {"type":"response.output_text.delta","delta":"好"}',
      "",
      ""
    ].join("\n"),
    (event) => collected.push(event)
  );

  assert.equal(remaining, "");
  assert.equal(collected.length, 2);
  assert.deepEqual(collected[0].data, {
    type: "response.output_text.delta",
    delta: "你"
  });
  assert.deepEqual(collected[1].data, {
    type: "response.output_text.delta",
    delta: "好"
  });
});

test("CRLF 行结束符的事件流可正常解析（CRLF 回归）", () => {
  const collected = [];
  const remaining = consumeSseBuffer(
    [
      'event: message',
      'data: {"type":"response.output_text.delta","delta":"你"}',
      "",
      'event: message',
      'data: {"type":"response.output_text.delta","delta":"好"}',
      ""
    ].join("\r\n") + "\r\n",
    (event) => collected.push(event)
  );

  assert.equal(remaining, "");
  assert.equal(collected.length, 2);
  assert.deepEqual(collected[0].data, { type: "response.output_text.delta", delta: "你" });
  assert.deepEqual(collected[1].data, { type: "response.output_text.delta", delta: "好" });
});

test("CRLF 在 chunk 边界被拆开时仍可解析", () => {
  const collected = [];
  let buffer = consumeSseBuffer('event: message\r', (event) => collected.push(event));
  assert.equal(collected.length, 0);

  buffer += '\ndata: {"type":"response.output_text.delta","delta":"跨块"}\r\n\r\n';
  buffer = consumeSseBuffer(buffer, (event) => collected.push(event));

  assert.equal(buffer, "");
  assert.equal(collected.length, 1);
  assert.deepEqual(collected[0].data, { type: "response.output_text.delta", delta: "跨块" });
});

test("仅 CR 作为行结束符也可解析（流结束时 flush 尾部 CR）", () => {
  const collected = [];
  const pending = consumeSseBuffer(
    'event: message\rdata: {"type":"response.output_text.delta","delta":"CR"}\r\r',
    (event) => collected.push(event)
  );
  // 末尾单独 CR 保留为跨块状态；流结束补换行后应完整解析。
  const remaining = consumeSseBuffer(pending + "\n", (event) => collected.push(event));

  assert.equal(remaining, "");
  assert.equal(collected.length, 1);
  assert.deepEqual(collected[0].data, { type: "response.output_text.delta", delta: "CR" });
});

test("CRLF 在事件行内跨块时不丢事件名，错误终态仍为 error（回归）", () => {
  // 在 event 行的 CR/LF 之间切块：旧实现会把块尾 CR 转 LF，下一块 LF 形成伪空行，
  // 事件名丢失后退化为 message，错误事件最终被 finalize 成 success。
  const collected = [];
  let buffer = consumeSseBuffer("event: channel_test.error\r", (event) => collected.push(event));
  assert.equal(collected.length, 0);

  buffer = consumeSseBuffer(
    buffer + '\ndata: {"error":"upstream boom"}\r\n\r\n',
    (event) => collected.push(event)
  );

  assert.equal(buffer, "");
  assert.equal(collected.length, 1);
  assert.equal(collected[0].event, "channel_test.error");
  assert.deepEqual(collected[0].data, { error: "upstream boom" });

  const result = createChannelTestState();
  for (const event of collected) applyChannelTestStreamEvent(result, event);
  finalizeChannelTestResult(result);
  assert.equal(result.phase, "error");
  assert.equal(result.error, "upstream boom");
});

test("单个事件被拆成多个 chunk 时跨调用保留缓冲", () => {
  const collected = [];
  let buffer = 'event: message\ndata: {"type":"response.output';
  buffer = consumeSseBuffer(buffer, (event) => collected.push(event));
  assert.equal(collected.length, 0);

  buffer += '_text.delta","delta":"你"}\n\n';
  consumeSseBuffer(buffer, (event) => collected.push(event));
  assert.equal(collected.length, 1);
  assert.deepEqual(collected[0].data, {
    type: "response.output_text.delta",
    delta: "你"
  });
});

test("data: [DONE] 终止", () => {
  const collected = [];
  consumeSseBuffer('data: [DONE]\n\n', (event) => collected.push(event));

  assert.equal(collected.length, 1);
  assert.equal(collected[0].event, "message");
  assert.equal(collected[0].data, "[DONE]");
});

test("event: 缺失时使用默认事件名", () => {
  const event = parseSseChunk('data: {"type":"response.completed"}');
  assert.equal(event.event, "message");
  assert.deepEqual(event.data, { type: "response.completed" });
});

test("多行 data: 拼接", () => {
  const event = parseSseChunk("data: 第一行\ndata: 第二行");
  assert.equal(event.event, "message");
  assert.equal(event.raw, "第一行\n第二行");
  assert.equal(event.data, "第一行\n第二行");
});

test("流结束时缓冲区残留事件能被 flush 出来", () => {
  const collected = [];
  let buffer = 'event: channel_test.completed\ndata: {"status_code":200}';
  buffer = consumeSseBuffer(buffer, (event) => collected.push(event));
  assert.equal(collected.length, 0);

  buffer += "\n\n";
  consumeSseBuffer(buffer, (event) => collected.push(event));
  assert.equal(collected.length, 1);
  assert.equal(collected[0].event, "channel_test.completed");
  assert.deepEqual(collected[0].data, { status_code: 200 });
});

test("无数据的事件应被忽略", () => {
  const event = parseSseChunk("event: message\n:");
  assert.equal(event, null);
});

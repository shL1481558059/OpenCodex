import { describe, expect, it } from "vitest";
import { normalizeRecentErrorsPayload } from "./errors";

describe("normalizeRecentErrorsPayload", () => {
  it("归一化错误条目", () => {
    const errors = normalizeRecentErrorsPayload([
      {
        id: "log-1",
        created_at: 1700000000,
        model: " gpt-5 ",
        upstream_model: "gpt-5-up",
        channel_id: " channel-1 ",
        channel_name: "渠道",
        status_code: 500,
        error: " upstream timeout ",
      },
      { id: "log-2", status_code: null },
    ]);
    expect(errors[0]).toEqual({
      id: "log-1",
      created_at: 1700000000,
      model: "gpt-5",
      upstream_model: "gpt-5-up",
      channel_id: "channel-1",
      channel_name: "渠道",
      status_code: 500,
      error: "upstream timeout",
    });
    expect(errors[1]).toEqual({
      id: "log-2",
      created_at: 0,
      model: "",
      upstream_model: "",
      channel_id: "",
      channel_name: "",
      status_code: null,
      error: "",
    });
  });

  it("非数组载荷返回空数组", () => {
    expect(normalizeRecentErrorsPayload(null)).toEqual([]);
    expect(normalizeRecentErrorsPayload({})).toEqual([]);
    expect(normalizeRecentErrorsPayload(undefined)).toEqual([]);
  });
});

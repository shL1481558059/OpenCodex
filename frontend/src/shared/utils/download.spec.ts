import { afterEach, describe, expect, it, vi } from "vitest";
import { downloadCsv, downloadJson, downloadText } from "./download";

describe("download helpers", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("downloadText 触发一次点击并释放 object URL", () => {
    const createObjectURL = vi.fn(() => "blob:mock");
    const revokeObjectURL = vi.fn();
    vi.stubGlobal("URL", { ...URL, createObjectURL, revokeObjectURL });
    const click = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {});
    downloadText("a.txt", "hello");
    expect(createObjectURL).toHaveBeenCalledTimes(1);
    expect(click).toHaveBeenCalledTimes(1);
    expect(revokeObjectURL).toHaveBeenCalledWith("blob:mock");
    vi.unstubAllGlobals();
  });

  it("downloadJson 序列化数据", () => {
    const createObjectURL = vi.fn((_blob: Blob) => "blob:mock");
    vi.stubGlobal("URL", { ...URL, createObjectURL, revokeObjectURL: vi.fn() });
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {});
    downloadJson("a.json", { a: 1 });
    const blob = createObjectURL.mock.calls[0]?.[0];
    expect(blob?.type).toContain("application/json");
    vi.unstubAllGlobals();
  });

  it("downloadCsv 处理逗号、引号与换行", async () => {
    let captured: Blob | null = null;
    vi.stubGlobal("URL", {
      ...URL,
      createObjectURL: (blob: Blob) => {
        captured = blob;
        return "blob:mock";
      },
      revokeObjectURL: vi.fn(),
    });
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {});
    downloadCsv("a.csv", [["a", 'b"c'], ["d,e", "f\ng"]]);
    const text = await captured!.text();
    expect(text).toContain('"b""c"');
    expect(text).toContain('"d,e"');
    vi.unstubAllGlobals();
  });
});

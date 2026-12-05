/** 触发浏览器下载一个文本文件。 */
export function downloadText(filename: string, content: string, mimeType = "text/plain;charset=utf-8"): void {
  const blob = new Blob([content], { type: mimeType });
  const url = URL.createObjectURL(blob);
  try {
    const link = document.createElement("a");
    link.href = url;
    link.download = filename;
    link.style.display = "none";
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
  } finally {
    URL.revokeObjectURL(url);
  }
}

/** 下载 JSON 文件（默认格式化，便于人工检查）。 */
export function downloadJson(filename: string, data: unknown, pretty = true): void {
  downloadText(filename, JSON.stringify(data, null, pretty ? 2 : 0), "application/json;charset=utf-8");
}

/** 下载 CSV 文件，自动处理 BOM 以便 Excel 正确识别 UTF-8。 */
export function downloadCsv(filename: string, rows: string[][]): void {
  const escapeCell = (cell: string): string => {
    if (/[",\n\r]/.test(cell)) return `"${cell.replace(/"/g, '""')}"`;
    return cell;
  };
  const content = rows.map((row) => row.map((cell) => escapeCell(String(cell ?? ""))).join(",")).join("\r\n");
  downloadText(filename, `\uFEFF${content}`, "text/csv;charset=utf-8");
}

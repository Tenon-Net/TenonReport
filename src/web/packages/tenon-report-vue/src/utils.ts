/**
 * 构造绑定到组件内部原生元素的 `data-testid` 属性对象（常用于 Naive UI `:input-props`）。
 */
export function testIdProps(id: string): Record<string, string> {
  return { 'data-testid': id };
}

/**
 * 通过临时 Object URL 触发浏览器下载指定 Blob 文件。
 */
export function downloadBlobAsFile(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
}

/**
 * 将原始字节流触发为浏览器文件下载。
 */
export function downloadBytesAsFile(
  bytes: Uint8Array,
  fileName: string,
  mimeType = 'application/pdf',
): void {
  downloadBlobAsFile(new Blob([bytes as BlobPart], { type: mimeType }), fileName);
}

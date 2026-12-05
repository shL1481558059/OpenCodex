export interface RestartBackendResult {
  admin_url?: string;
}

function tauriWindow(): { __TAURI_INTERNALS__?: unknown; __TAURI__?: unknown } {
  return window as unknown as { __TAURI_INTERNALS__?: unknown; __TAURI__?: unknown };
}

export function isTauriRuntime(): boolean {
  const host = tauriWindow();
  return Boolean(host.__TAURI_INTERNALS__ || host.__TAURI__);
}

export async function restartBackend(): Promise<RestartBackendResult | undefined> {
  const { invoke } = await import("@tauri-apps/api/core");
  return invoke<RestartBackendResult>("restart_backend");
}

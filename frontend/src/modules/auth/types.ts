export interface SessionUser {
  user_id: string;
  username: string;
  role: string;
  enabled: boolean;
}

export interface SessionResponse {
  authenticated: boolean;
  user: SessionUser | null;
}

export interface SetupModelCatalogSync {
  status: string;
  result?: {
    models?: { created?: number };
  } | null;
  error?: string | null;
}

export interface SystemSettingsSnapshot {
  access_mode?: string;
  port?: number | string;
  restart_required?: boolean;
  admin_url?: string;
  [key: string]: unknown;
}

export interface SetupStatusResponse {
  setup_required: boolean;
  has_users: boolean;
  environment_superadmin_configured: boolean;
  system_settings: SystemSettingsSnapshot | null;
}

export interface SetupCompleteResponse {
  session: SessionResponse;
  system_settings: SystemSettingsSnapshot;
  model_catalog_sync?: SetupModelCatalogSync | null;
}

export interface SetupRequestPayload {
  username: string;
  password: string;
  system_settings: {
    access_mode: string;
    port: number;
  };
}

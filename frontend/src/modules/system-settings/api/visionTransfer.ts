import { request } from "@/shared/http/client";

export interface VisionTransferCandidate {
  channel_id: string;
  channel_name: string;
  channel_type: string;
  model: string;
  upstream_model: string;
}

export interface VisionTransferCandidateListResponse {
  owner_username: string;
  candidates: VisionTransferCandidate[];
}

export interface VisionTransferConfigItem {
  channel_id: string;
  model: string;
}

export interface VisionTransferSavePayload {
  owner_username?: string;
  primary: VisionTransferConfigItem;
  fallback: VisionTransferConfigItem | null;
}

export interface VisionTransferStatus {
  channel_id: string;
  channel_name: string;
  channel_type: string;
  model: string;
  upstream_model: string;
  available: boolean;
  reason: string;
}

export interface VisionTransferSettings {
  owner_username: string;
  configured: boolean;
  primary: VisionTransferStatus | null;
  fallback: VisionTransferStatus | null;
  updated_at: number;
}

function ownerQuery(ownerUsername?: string): Record<string, unknown> {
  return { owner_username: ownerUsername };
}

export function getVisionTransferSettings(
  ownerUsername?: string,
  signal?: AbortSignal,
): Promise<VisionTransferSettings> {
  return request<VisionTransferSettings>("/system-settings/vision-transfer", {
    query: ownerQuery(ownerUsername),
    signal,
  });
}

export function listVisionTransferCandidates(
  ownerUsername?: string,
  signal?: AbortSignal,
): Promise<VisionTransferCandidateListResponse> {
  return request<VisionTransferCandidateListResponse>("/system-settings/vision-transfer/candidates", {
    query: ownerQuery(ownerUsername),
    signal,
  });
}

export function saveVisionTransferSettings(
  payload: VisionTransferSavePayload,
  signal?: AbortSignal,
): Promise<VisionTransferSettings> {
  return request<VisionTransferSettings>("/system-settings/vision-transfer", {
    method: "PUT",
    body: payload,
    signal,
  });
}

export function deleteVisionTransferSettings(
  ownerUsername?: string,
  signal?: AbortSignal,
): Promise<unknown> {
  return request("/system-settings/vision-transfer", {
    method: "DELETE",
    query: ownerQuery(ownerUsername),
    signal,
  });
}

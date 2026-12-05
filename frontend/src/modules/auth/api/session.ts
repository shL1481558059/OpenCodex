import { request } from "@/shared/http/client";
import type {
  SessionResponse,
  SetupCompleteResponse,
  SetupRequestPayload,
  SetupStatusResponse,
} from "../types";

export function getSetupStatus(): Promise<SetupStatusResponse> {
  return request<SetupStatusResponse>("/setup/status");
}

export function submitSetup(payload: SetupRequestPayload): Promise<SetupCompleteResponse> {
  return request<SetupCompleteResponse>("/setup", { method: "POST", body: payload });
}

export function getSession(): Promise<SessionResponse> {
  return request<SessionResponse>("/session");
}

export function loginRequest(username: string, password: string): Promise<SessionResponse> {
  const form = new URLSearchParams();
  form.set("username", username);
  form.set("password", password);
  return request<SessionResponse>("/login", {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: form.toString(),
  });
}

export function logoutRequest(): Promise<unknown> {
  return request("/logout", { method: "POST", body: "{}" });
}

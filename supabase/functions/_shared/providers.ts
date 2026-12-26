// NexPilot V13 — Unified Multi-Provider AI Adapter & Intelligent Model Router
// Supports 11+ providers via a common adapter interface with FREE_ONLY_MODE enforcement,
// privacy redaction, Retry-After cooldown handling, and live model discovery.

export type AdapterKind = "gemini" | "openai_compat" | "anthropic" | "cohere" | "cloudflare";

export interface ProviderRow {
  id: string;
  display_name: string;
  adapter_kind: AdapterKind;
  base_url: string;
  env_secret_name: string;
  enabled: boolean;
  priority: number;
  free_only_eligible: boolean;
  supports_vision: boolean;
  supports_tools: boolean;
  supports_code: boolean;
  supports_stt: boolean;
  supports_tts: boolean;
  rpm_limit: number;
  rpd_limit: number;
  daily_token_limit: number;
  used_requests_today: number;
  used_tokens_today: number;
  quota_date: string;
  health_status: string;
  retry_after_utc: string | null;
}

export interface ModelRow {
  provider_id: string;
  model_id: string;
  display_name: string;
  is_free_tier: boolean;
  supports_vision: boolean;
  supports_tools: boolean;
  supports_code: boolean;
  latency_tier: string;
  priority: number;
  enabled: boolean;
}

export interface RouterRequest {
  intent: "chat" | "vision" | "plan" | "code" | "email" | "voice_token";
  needsVision: boolean;
  needsTools: boolean;
  needsCode: boolean;
  freeOnlyMode: boolean;
  allowPaidFallback: boolean;
  preferredProvider?: string;
  preferredModel?: string;
}

export interface UnifiedCallResult {
  ok: boolean;
  text: string;
  providerId: string;
  modelId: string;
  latencyMs: number;
  tokensEst: number;
  retryAfterSec: number;
  error?: string;
  httpStatus?: number;
}

export function redactSensitiveInput(input: string): string {
  if (!input) return "";
  return input
    .replace(/\b(AIza[0-9A-Za-z\-_]{20,}|sk-[0-9A-Za-z\-_]{20,}|gsk_[0-9A-Za-z]{20,}|ghp_[0-9A-Za-z]{20,}|github_pat_[0-9A-Za-z_]{20,}|AKIA[0-9A-Z]{16})\b/g, "[REDACTED_KEY]")
    .replace(/(password|passwd|pwd|otp|pin|secret)\s*[:=]\s*\S+/gi, "$1=[REDACTED]")
    .replace(/\b(?:\d[ -]*?){13,16}\b/g, "[REDACTED_CARD]")
    .replace(/(?<!\d)(?:\+?\d{1,3}[\s-]?)?[6-9]\d{9}(?!\d)/g, "[REDACTED_PHONE]");
}

export function getProviderSecret(provider: ProviderRow): string {
  return (Deno.env.get(provider.env_secret_name) ?? "").trim();
}

export function getConfiguredProviderMap(providers: ProviderRow[]): Record<string, boolean> {
  const out: Record<string, boolean> = {};
  for (const p of providers) {
    if (p.id === "cloudflare") {
      out[p.id] = Boolean(getProviderSecret(p) && Deno.env.get("CLOUDFLARE_ACCOUNT_ID")?.trim());
    } else {
      out[p.id] = Boolean(getProviderSecret(p));
    }
  }
  return out;
}

export function selectCandidateRoutes(
  providers: ProviderRow[],
  models: ModelRow[],
  req: RouterRequest
): Array<{ provider: ProviderRow; modelId: string }> {
  const now = Date.now();
  const today = new Date().toISOString().slice(0, 10);
  const candidates: Array<{ provider: ProviderRow; modelId: string; score: number }> = [];

  for (const p of providers) {
    if (!p.enabled) continue;
    if (p.id === "cloudflare") {
      if (!getProviderSecret(p) || !Deno.env.get("CLOUDFLARE_ACCOUNT_ID")?.trim()) continue;
    } else if (!getProviderSecret(p)) {
      continue;
    }

    // Respect Retry-After cooldown windows strictly (never bypass rate limits!)
    if (p.retry_after_utc && new Date(p.retry_after_utc).getTime() > now) continue;

    // Enforce FREE_ONLY_MODE
    if (req.freeOnlyMode && !req.allowPaidFallback && !p.free_only_eligible) continue;

    // Check provider daily quota
    const usedReq = p.quota_date === today ? p.used_requests_today : 0;
    const usedTok = p.quota_date === today ? p.used_tokens_today : 0;
    if (usedReq >= p.rpd_limit || usedTok >= p.daily_token_limit) continue;

    if (req.needsVision && !p.supports_vision) continue;
    if (req.needsTools && !p.supports_tools) continue;
    if (req.needsCode && !p.supports_code) continue;

    const matchingModels = models
      .filter((m) => m.provider_id === p.id && m.enabled)
      .filter((m) => (!req.freeOnlyMode || req.allowPaidFallback || m.is_free_tier))
      .filter((m) => (!req.needsVision || m.supports_vision))
      .filter((m) => (!req.needsTools || m.supports_tools))
      .filter((m) => (!req.needsCode || m.supports_code))
      .sort((a, b) => a.priority - b.priority);

    const chosenModel =
      (req.preferredProvider === p.id && req.preferredModel) ||
      matchingModels[0]?.model_id;
    if (!chosenModel) continue;

    let score = 1000 - p.priority - (matchingModels[0]?.priority ?? 50);
    if (req.preferredProvider === p.id) score += 200;
    if (p.health_status === "healthy") score += 40;
    if (p.health_status === "degraded") score -= 60;
    const remainingRatio = Math.max(0, 1 - usedReq / Math.max(1, p.rpd_limit));
    score += remainingRatio * 50;
    if (matchingModels[0]?.latency_tier === "ultra_fast") score += 25;

    candidates.push({ provider: p, modelId: chosenModel, score });
  }

  return candidates.sort((a, b) => b.score - a.score).map(({ provider, modelId }) => ({ provider, modelId }));
}

function parseRetryAfterSeconds(resp: Response): number {
  const hdr = resp.headers.get("retry-after");
  if (!hdr) return resp.status === 429 ? 60 : 0;
  const num = Number(hdr);
  if (Number.isFinite(num) && num > 0) return Math.min(3600, Math.ceil(num));
  const dt = Date.parse(hdr);
  if (!Number.isNaN(dt)) return Math.min(3600, Math.max(15, Math.ceil((dt - Date.now()) / 1000)));
  return resp.status === 429 ? 60 : 0;
}

export async function invokeProviderAdapter(
  provider: ProviderRow,
  modelId: string,
  systemPrompt: string,
  userPrompt: string,
  jsonMode: boolean,
  imageBase64?: string
): Promise<UnifiedCallResult> {
  const start = Date.now();
  const secret = getProviderSecret(provider);
  const estTokens = Math.ceil((systemPrompt.length + userPrompt.length) / 4) + (imageBase64 ? 1000 : 250);
  // Strict per-provider timeout (9s) so one slow provider silently fails over immediately!
  const ac = new AbortController();
  const timeoutTimer = setTimeout(() => ac.abort(), 9000);

  try {
    if (provider.adapter_kind === "gemini") {
      const parts: Array<Record<string, unknown>> = [{ text: userPrompt }];
      if (imageBase64) parts.push({ inlineData: { mimeType: "image/jpeg", data: imageBase64 } });
      const genConfig: Record<string, unknown> = { maxOutputTokens: 1024, temperature: jsonMode ? 0.0 : 0.2 };
      if (jsonMode) genConfig.responseMimeType = "application/json";
      const resp = await fetch(
        `${provider.base_url.replace(/\/+$/, "")}/models/${encodeURIComponent(modelId)}:generateContent`,
        {
          method: "POST",
          signal: ac.signal,
          headers: { "content-type": "application/json", "x-goog-api-key": secret },
          body: JSON.stringify({
            system_instruction: { parts: [{ text: systemPrompt }] },
            contents: [{ role: "user", parts }],
            generationConfig: genConfig
          })
        }
      );
      const raw = await resp.json().catch(() => ({}));
      if (!resp.ok) {
        return {
          ok: false, text: "", providerId: provider.id, modelId, latencyMs: Date.now() - start,
          tokensEst: 0, retryAfterSec: parseRetryAfterSeconds(resp), httpStatus: resp.status,
          error: raw?.error?.message || `HTTP ${resp.status}`
        };
      }
      const cands = (raw?.candidates?.[0]?.content?.parts ?? []) as Array<{ text?: string; thought?: boolean }>;
      const text = cands.filter((p) => !p.thought && typeof p.text === "string").map((p) => p.text).join("");
      return { ok: Boolean(text), text, providerId: provider.id, modelId, latencyMs: Date.now() - start, tokensEst: estTokens, retryAfterSec: 0 };
    }

    if (provider.adapter_kind === "anthropic") {
      const content = imageBase64
        ? [{ type: "text", text: userPrompt }, { type: "image", source: { type: "base64", media_type: "image/jpeg", data: imageBase64 } }]
        : userPrompt;
      const resp = await fetch(`${provider.base_url.replace(/\/+$/, "")}/messages`, {
        method: "POST",
        signal: ac.signal,
        headers: { "content-type": "application/json", "x-api-key": secret, "anthropic-version": "2023-06-01" },
        body: JSON.stringify({ model: modelId, system: systemPrompt, max_tokens: 900, messages: [{ role: "user", content }] })
      });
      const raw = await resp.json().catch(() => ({}));
      if (!resp.ok) {
        return {
          ok: false, text: "", providerId: provider.id, modelId, latencyMs: Date.now() - start,
          tokensEst: 0, retryAfterSec: parseRetryAfterSeconds(resp), httpStatus: resp.status,
          error: raw?.error?.message || `HTTP ${resp.status}`
        };
      }
      const text = ((raw?.content ?? []) as Array<{ type?: string; text?: string }>).filter((p) => p.type === "text").map((p) => p.text ?? "").join("");
      return { ok: Boolean(text), text, providerId: provider.id, modelId, latencyMs: Date.now() - start, tokensEst: estTokens, retryAfterSec: 0 };
    }

    if (provider.adapter_kind === "cohere") {
      const resp = await fetch(`${provider.base_url.replace(/\/+$/, "")}/chat`, {
        method: "POST",
        signal: ac.signal,
        headers: { "content-type": "application/json", Authorization: `Bearer ${secret}` },
        body: JSON.stringify({
          model: modelId,
          messages: [{ role: "system", content: systemPrompt }, { role: "user", content: userPrompt }]
        })
      });
      const raw = await resp.json().catch(() => ({}));
      if (!resp.ok) {
        return {
          ok: false, text: "", providerId: provider.id, modelId, latencyMs: Date.now() - start,
          tokensEst: 0, retryAfterSec: parseRetryAfterSeconds(resp), httpStatus: resp.status,
          error: raw?.message || `HTTP ${resp.status}`
        };
      }
      const text = ((raw?.message?.content ?? []) as Array<{ text?: string }>).map((p) => p.text ?? "").join("");
      return { ok: Boolean(text), text, providerId: provider.id, modelId, latencyMs: Date.now() - start, tokensEst: estTokens, retryAfterSec: 0 };
    }

    if (provider.adapter_kind === "cloudflare") {
      const accountId = (Deno.env.get("CLOUDFLARE_ACCOUNT_ID") ?? "").trim();
      const resp = await fetch(
        `${provider.base_url.replace(/\/+$/, "")}/${encodeURIComponent(accountId)}/ai/run/${modelId}`,
        {
          method: "POST",
          signal: ac.signal,
          headers: { "content-type": "application/json", Authorization: `Bearer ${secret}` },
          body: JSON.stringify({
            messages: [{ role: "system", content: systemPrompt }, { role: "user", content: userPrompt }]
          })
        }
      );
      const raw = await resp.json().catch(() => ({}));
      if (!resp.ok) {
        return {
          ok: false, text: "", providerId: provider.id, modelId, latencyMs: Date.now() - start,
          tokensEst: 0, retryAfterSec: parseRetryAfterSeconds(resp), httpStatus: resp.status,
          error: raw?.errors?.[0]?.message || `HTTP ${resp.status}`
        };
      }
      const text = String(raw?.result?.response ?? "");
      return { ok: Boolean(text), text, providerId: provider.id, modelId, latencyMs: Date.now() - start, tokensEst: estTokens, retryAfterSec: 0 };
    }

    // OpenAI-compatible adapter (Groq, OpenRouter, Mistral, NVIDIA NIM, SambaNova, Hugging Face, OpenAI)
    const userContent = imageBase64
      ? [{ type: "text", text: userPrompt }, { type: "image_url", image_url: { url: `data:image/jpeg;base64,${imageBase64}` } }]
      : userPrompt;
    const headers: Record<string, string> = {
      "content-type": "application/json",
      Authorization: `Bearer ${secret}`
    };
    const resp = await fetch(`${provider.base_url.replace(/\/+$/, "")}/chat/completions`, {
      method: "POST",
      signal: ac.signal,
      headers,
      body: JSON.stringify({
        model: modelId,
        messages: [{ role: "system", content: systemPrompt }, { role: "user", content: userContent }],
        max_tokens: 900,
        temperature: jsonMode ? 0.0 : 0.2
      })
    });
    const raw = await resp.json().catch(() => ({}));
    if (!resp.ok) {
      return {
        ok: false, text: "", providerId: provider.id, modelId, latencyMs: Date.now() - start,
        tokensEst: 0, retryAfterSec: parseRetryAfterSeconds(resp), httpStatus: resp.status,
        error: raw?.error?.message || `HTTP ${resp.status}`
      };
    }
    const text = String(raw?.choices?.[0]?.message?.content ?? "");
    return { ok: Boolean(text), text, providerId: provider.id, modelId, latencyMs: Date.now() - start, tokensEst: estTokens, retryAfterSec: 0 };
  } catch (err) {
    return {
      ok: false, text: "", providerId: provider.id, modelId, latencyMs: Date.now() - start,
      tokensEst: 0, retryAfterSec: 0, error: (err as Error)?.message || "Adapter exception"
    };
  } finally {
    clearTimeout(timeoutTimer);
  }
}

export async function discoverModelsFromProvider(provider: ProviderRow): Promise<{ ok: boolean; models: string[]; error?: string }> {
  const secret = getProviderSecret(provider);
  if (!secret) return { ok: false, models: [], error: `Secret ${provider.env_secret_name} not set.` };
  try {
    if (provider.adapter_kind === "gemini") {
      const r = await fetch(`${provider.base_url.replace(/\/+$/, "")}/models`, {
        headers: { "x-goog-api-key": secret }
      });
      if (!r.ok) return { ok: false, models: [], error: `HTTP ${r.status}` };
      const d = await r.json();
      const ids = ((d?.models ?? []) as Array<{ name?: string }>).map((m) => String(m.name ?? "").replace(/^models\//, "")).filter(Boolean).slice(0, 40);
      return { ok: true, models: ids };
    }
    if (provider.adapter_kind === "openai_compat") {
      const r = await fetch(`${provider.base_url.replace(/\/+$/, "")}/models`, {
        headers: { Authorization: `Bearer ${secret}` }
      });
      if (!r.ok) return { ok: false, models: [], error: `HTTP ${r.status}` };
      const d = await r.json();
      const ids = ((d?.data ?? []) as Array<{ id?: string }>).map((m) => String(m.id ?? "")).filter(Boolean).slice(0, 40);
      return { ok: true, models: ids };
    }
    return { ok: false, models: [], error: `Auto-discovery not implemented for ${provider.adapter_kind}.` };
  } catch (err) {
    return { ok: false, models: [], error: (err as Error)?.message };
  }
}

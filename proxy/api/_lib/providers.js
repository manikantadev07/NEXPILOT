// NexPilot V14 — Standalone Vercel Multi-Provider AI Router (Zero Supabase required!)
// Reads ALL provider API keys directly from Vercel Environment Variables (`process.env`).
// Silently rotates across configured providers on timeout/429/error — NEVER exposes provider names,
// model IDs, or tier exhaustion messages to end users (all diagnostics go strictly to Vercel server logs).

import { extractCandidateText, redactSensitiveInput } from "./security.js";

const cooldownUntil = new Map(); // providerId -> epochMs
const PER_PROVIDER_TIMEOUT_MS = 9000;
const MAX_SILENT_ATTEMPTS = 3;

export function getProviderRegistry() {
  return [
    {
      id: "gemini",
      kind: "gemini",
      secretEnv: "GEMINI_API_KEY",
      modelEnv: "GEMINI_TEXT_MODEL",
      defaultModel: "gemini-helium",
      baseUrl: "https://generativelanguage.googleapis.com/v1beta",
      freeEligible: true,
      vision: true,
      jsonMode: true,
      priority: 10
    },
    {
      id: "groq",
      kind: "openai_compat",
      secretEnv: "GROQ_API_KEY",
      modelEnv: "GROQ_MODEL",
      defaultModel: "llama-3.3-70b-versatile",
      baseUrl: "https://api.groq.com/openai/v1",
      freeEligible: true,
      vision: false,
      jsonMode: true,
      priority: 20
    },
    {
      id: "openrouter",
      kind: "openai_compat",
      secretEnv: "OPENROUTER_API_KEY",
      modelEnv: "OPENROUTER_MODEL",
      defaultModel: "meta-llama/llama-3.3-70b-instruct:free",
      baseUrl: "https://openrouter.ai/api/v1",
      freeEligible: true,
      vision: true,
      jsonMode: false,
      priority: 30
    },
    {
      id: "cloudflare",
      kind: "cloudflare",
      secretEnv: "CLOUDFLARE_API_TOKEN",
      extraEnv: "CLOUDFLARE_ACCOUNT_ID",
      modelEnv: "CLOUDFLARE_MODEL",
      defaultModel: "@cf/meta/llama-3.1-8b-instruct",
      baseUrl: "https://api.cloudflare.com/client/v4/accounts",
      freeEligible: true,
      vision: false,
      jsonMode: false,
      priority: 40
    },
    {
      id: "sambanova",
      kind: "openai_compat",
      secretEnv: "SAMBANOVA_API_KEY",
      modelEnv: "SAMBANOVA_MODEL",
      defaultModel: "Meta-Llama-3.3-70B-Instruct",
      baseUrl: "https://api.sambanova.ai/v1",
      freeEligible: true,
      vision: false,
      jsonMode: false,
      priority: 50
    },
    {
      id: "mistral",
      kind: "openai_compat",
      secretEnv: "MISTRAL_API_KEY",
      modelEnv: "MISTRAL_MODEL",
      defaultModel: "mistral-small-latest",
      baseUrl: "https://api.mistral.ai/v1",
      freeEligible: true,
      vision: false,
      jsonMode: true,
      priority: 60
    },
    {
      id: "nvidia",
      kind: "openai_compat",
      secretEnv: "NVIDIA_API_KEY",
      modelEnv: "NVIDIA_MODEL",
      defaultModel: "meta/llama-3.3-70b-instruct",
      baseUrl: "https://integrate.api.nvidia.com/v1",
      freeEligible: true,
      vision: true,
      jsonMode: false,
      priority: 70
    },
    {
      id: "cohere",
      kind: "cohere",
      secretEnv: "COHERE_API_KEY",
      modelEnv: "COHERE_MODEL",
      defaultModel: "command-r",
      baseUrl: "https://api.cohere.com/v2",
      freeEligible: true,
      vision: false,
      jsonMode: false,
      priority: 80
    },
    {
      id: "huggingface",
      kind: "openai_compat",
      secretEnv: "HF_API_TOKEN",
      modelEnv: "HF_MODEL",
      defaultModel: "meta-llama/Llama-3.3-70B-Instruct",
      baseUrl: "https://router.huggingface.co/v1",
      freeEligible: true,
      vision: false,
      jsonMode: false,
      priority: 90
    },
    {
      id: "openai",
      kind: "openai_compat",
      secretEnv: "OPENAI_API_KEY",
      modelEnv: "OPENAI_MODEL",
      defaultModel: "gpt-4o-mini",
      baseUrl: "https://api.openai.com/v1",
      freeEligible: false,
      vision: true,
      jsonMode: true,
      priority: 100
    },
    {
      id: "anthropic",
      kind: "anthropic",
      secretEnv: "ANTHROPIC_API_KEY",
      modelEnv: "ANTHROPIC_MODEL",
      defaultModel: "claude-3-5-haiku-latest",
      baseUrl: "https://api.anthropic.com/v1",
      freeEligible: false,
      vision: true,
      jsonMode: false,
      priority: 110
    }
  ];
}

function isSecretSet(p) {
  const key = process.env[p.secretEnv]?.trim();
  if (!key) return false;
  if (p.extraEnv && !process.env[p.extraEnv]?.trim()) return false;
  return true;
}

export function getConfiguredStatusMap() {
  const map = {};
  for (const p of getProviderRegistry()) {
    map[p.id] = isSecretSet(p);
  }
  map.tavily = Boolean(process.env.TAVILY_API_KEY?.trim());
  map.brave = Boolean(process.env.BRAVE_API_KEY?.trim());
  return map;
}

function parseRetryAfterMs(resp) {
  const hdr = resp.headers.get("retry-after");
  if (!hdr) return resp.status === 429 ? 60_000 : 0;
  const num = Number(hdr);
  if (Number.isFinite(num) && num > 0) return Math.min(3_600_000, Math.ceil(num) * 1000);
  const dt = Date.parse(hdr);
  if (!Number.isNaN(dt)) return Math.min(3_600_000, Math.max(15_000, dt - Date.now()));
  return resp.status === 429 ? 60_000 : 0;
}

function selectRoutes({ needsVision = false } = {}) {
  const freeOnly = (process.env.FREE_ONLY_MODE ?? "true").trim().toLowerCase() !== "false";
  const allowPaidFallback = (process.env.ALLOW_PAID_FALLBACK ?? "false").trim().toLowerCase() === "true";
  const now = Date.now();

  return getProviderRegistry()
    .filter((p) => isSecretSet(p))
    .filter((p) => (cooldownUntil.get(p.id) ?? 0) <= now)
    .filter((p) => !needsVision || p.vision)
    .filter((p) => !freeOnly || allowPaidFallback || p.freeEligible)
    .sort((a, b) => a.priority - b.priority);
}

async function callSingleProvider(provider, { systemPrompt, userPrompt, jsonMode = false, responseSchema = null, imageBase64 = "", maxTokens = 800, enableGoogleSearch = false }) {
  const secret = process.env[provider.secretEnv].trim();
  const model = (process.env[provider.modelEnv] || provider.defaultModel).trim();
  const ac = new AbortController();
  const timer = setTimeout(() => ac.abort(), PER_PROVIDER_TIMEOUT_MS);
  const started = Date.now();

  try {
    if (provider.kind === "gemini") {
      const parts = [{ text: userPrompt }];
      if (imageBase64) parts.push({ inlineData: { mimeType: "image/jpeg", data: imageBase64 } });
      const genConfig = { maxOutputTokens: maxTokens, temperature: jsonMode ? 0.0 : 0.2 };
      if (jsonMode) {
        genConfig.responseMimeType = "application/json";
        if (responseSchema) genConfig.responseSchema = responseSchema;
      }
      const body = {
        system_instruction: { parts: [{ text: systemPrompt }] },
        contents: [{ role: "user", parts }],
        generationConfig: genConfig
      };
      if (enableGoogleSearch && !jsonMode && !imageBase64) {
        body.tools = [{ google_search: {} }];
      }
      const resp = await fetch(`${provider.baseUrl}/models/${encodeURIComponent(model)}:generateContent`, {
        method: "POST",
        signal: ac.signal,
        headers: { "content-type": "application/json", "x-goog-api-key": secret },
        body: JSON.stringify(body)
      });
      const raw = await resp.json().catch(() => ({}));
      if (!resp.ok) {
        return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp), ms: Date.now() - started };
      }
      const text = extractCandidateText(raw);
      return { ok: Boolean(text), text, status: resp.status, retryMs: 0, ms: Date.now() - started };
    }

    if (provider.kind === "anthropic") {
      const content = imageBase64
        ? [{ type: "text", text: userPrompt }, { type: "image", source: { type: "base64", media_type: "image/jpeg", data: imageBase64 } }]
        : userPrompt;
      const resp = await fetch(`${provider.baseUrl}/messages`, {
        method: "POST",
        signal: ac.signal,
        headers: { "content-type": "application/json", "x-api-key": secret, "anthropic-version": "2023-06-01" },
        body: JSON.stringify({ model, system: systemPrompt, max_tokens: maxTokens, messages: [{ role: "user", content }] })
      });
      const raw = await resp.json().catch(() => ({}));
      if (!resp.ok) return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp), ms: Date.now() - started };
      const text = (raw?.content ?? []).filter((c) => c.type === "text").map((c) => c.text ?? "").join("");
      return { ok: Boolean(text), text, status: resp.status, retryMs: 0, ms: Date.now() - started };
    }

    if (provider.kind === "cohere") {
      const resp = await fetch(`${provider.baseUrl}/chat`, {
        method: "POST",
        signal: ac.signal,
        headers: { "content-type": "application/json", Authorization: `Bearer ${secret}` },
        body: JSON.stringify({
          model,
          messages: [{ role: "system", content: systemPrompt }, { role: "user", content: userPrompt }]
        })
      });
      const raw = await resp.json().catch(() => ({}));
      if (!resp.ok) return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp), ms: Date.now() - started };
      const text = (raw?.message?.content ?? []).map((c) => c.text ?? "").join("");
      return { ok: Boolean(text), text, status: resp.status, retryMs: 0, ms: Date.now() - started };
    }

    if (provider.kind === "cloudflare") {
      const accountId = process.env.CLOUDFLARE_ACCOUNT_ID.trim();
      const resp = await fetch(`${provider.baseUrl}/${encodeURIComponent(accountId)}/ai/run/${model}`, {
        method: "POST",
        signal: ac.signal,
        headers: { "content-type": "application/json", Authorization: `Bearer ${secret}` },
        body: JSON.stringify({
          messages: [{ role: "system", content: systemPrompt }, { role: "user", content: userPrompt }]
        })
      });
      const raw = await resp.json().catch(() => ({}));
      if (!resp.ok) return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp), ms: Date.now() - started };
      const text = String(raw?.result?.response ?? "");
      return { ok: Boolean(text), text, status: resp.status, retryMs: 0, ms: Date.now() - started };
    }

    // OpenAI-compatible (Groq, OpenRouter, SambaNova, Mistral, NVIDIA NIM, Hugging Face, OpenAI)
    const userContent = imageBase64
      ? [{ type: "text", text: userPrompt }, { type: "image_url", image_url: { url: `data:image/jpeg;base64,${imageBase64}` } }]
      : userPrompt;
    const body = {
      model,
      messages: [{ role: "system", content: systemPrompt }, { role: "user", content: userContent }],
      max_tokens: maxTokens,
      temperature: jsonMode ? 0.0 : 0.2
    };
    if (jsonMode && provider.jsonMode) {
      body.response_format = { type: "json_object" };
    }
    const resp = await fetch(`${provider.baseUrl}/chat/completions`, {
      method: "POST",
      signal: ac.signal,
      headers: { "content-type": "application/json", Authorization: `Bearer ${secret}` },
      body: JSON.stringify(body)
    });
    const raw = await resp.json().catch(() => ({}));
    if (!resp.ok) return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp), ms: Date.now() - started };
    const text = String(raw?.choices?.[0]?.message?.content ?? "");
    return { ok: Boolean(text), text, status: resp.status, retryMs: 0, ms: Date.now() - started };
  } catch (err) {
    console.warn(`nexpilot-proxy: route ${provider.id} failed (${err?.name || "error"}) in ${Date.now() - started}ms`);
    return { ok: false, status: 0, retryMs: 0, ms: Date.now() - started };
  } finally {
    clearTimeout(timer);
  }
}

export async function runSilentFailover(opts) {
  const routes = selectRoutes({ needsVision: Boolean(opts.imageBase64) });
  if (routes.length === 0) {
    console.error("nexpilot-proxy: no eligible provider configured or all in cooldown.");
    return { ok: false, status: 503, error: "Cloud AI is temporarily busy. Local controls and browser search are ready." };
  }

  const safePrompt = opts.skipRedaction ? opts.userPrompt : redactSensitiveInput(opts.userPrompt);
  for (const provider of routes.slice(0, MAX_SILENT_ATTEMPTS)) {
    const res = await callSingleProvider(provider, { ...opts, userPrompt: safePrompt });
    if (res.ok) {
      console.info(`nexpilot-proxy: ok provider=${provider.id} ms=${res.ms}`);
      return { ok: true, text: res.text, status: 200 };
    }
    if (res.retryMs > 0) {
      cooldownUntil.set(provider.id, Date.now() + res.retryMs);
    }
    console.warn(`nexpilot-proxy: failover provider=${provider.id} status=${res.status} ms=${res.ms}`);
  }

  return { ok: false, status: 503, error: "Cloud AI is temporarily busy. Local controls and browser search are ready." };
}

export async function fetchFastWebContext(query) {
  const wantsWeb = /\b(latest|today|news|weather|price|score|search|current|2025|2026|2027|who is|what is the)\b/i.test(query);
  if (!wantsWeb) return "";

  const safeQuery = redactSensitiveInput(query);
  const ac = new AbortController();
  const timer = setTimeout(() => ac.abort(), 1800);

  try {
    if (process.env.TAVILY_API_KEY?.trim()) {
      const tr = await fetch("https://api.tavily.com/search", {
        method: "POST",
        signal: ac.signal,
        headers: { "content-type": "application/json" },
        body: JSON.stringify({ api_key: process.env.TAVILY_API_KEY.trim(), query: safeQuery, max_results: 3 })
      });
      if (tr.ok) {
        const td = await tr.json();
        const snips = (td?.results || []).slice(0, 3).map((r) => `- ${r.title}: ${r.content}`).join("\n");
        if (snips) return `\n\nWeb search results:\n${snips}`;
      }
    } else if (process.env.BRAVE_API_KEY?.trim()) {
      const br = await fetch(`https://api.search.brave.com/res/v1/web/search?q=${encodeURIComponent(safeQuery)}&count=3`, {
        signal: ac.signal,
        headers: { Accept: "application/json", "X-Subscription-Token": process.env.BRAVE_API_KEY.trim() }
      });
      if (br.ok) {
        const bd = await br.json();
        const snips = (bd?.web?.results || []).slice(0, 3).map((r) => `- ${r.title}: ${r.description}`).join("\n");
        if (snips) return `\n\nWeb search results:\n${snips}`;
      }
    }
  } catch {
    // Fast skip — never stall replies waiting for search grounding
  } finally {
    clearTimeout(timer);
  }
  return "";
}

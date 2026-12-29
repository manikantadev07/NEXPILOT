// NexPilot V16 — Standalone Vercel Multi-Provider AI Router (Zero Supabase required!)
// Optimized for lowest latency: fast-route ordering (Groq/SambaNova ahead of Gemini for text),
// Gemini thinkingBudget=0 with safe 400 fallback, micro response cache, tight per-endpoint timeouts,
// and silent rotation across configured providers without leaking provider/model/tier names.

import { extractCandidateText, redactSensitiveInput } from "./security.js";

const cooldownUntil = new Map(); // providerId -> epochMs
const fastTextCache = new Map(); // normalizedPrompt -> { text, expiresAt }
const MAX_CACHE_ENTRIES = 64;
const CACHE_TTL_MS = 5 * 60_000;
const DEFAULT_PROVIDER_TIMEOUT_MS = 4500;
const FAST_PROVIDER_TIMEOUT_MS = 2600;
const MAX_SILENT_ATTEMPTS = 11;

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
      visionModel: "meta-llama/llama-4-scout-17b-16e-instruct",
      baseUrl: "https://api.groq.com/openai/v1",
      freeEligible: true,
      vision: true,
      jsonMode: true,
      priority: 5
    },
    {
      id: "openrouter",
      kind: "openai_compat",
      secretEnv: "OPENROUTER_API_KEY",
      modelEnv: "OPENROUTER_MODEL",
      defaultModel: "meta-llama/llama-3.3-70b-instruct:free",
      visionModel: "openrouter/free",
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
      visionModel: "meta/llama-3.2-11b-vision-instruct",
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

export function isSecretSet(p) {
  const key = process.env[p.secretEnv]?.trim();
  if (!key) return false;
  if (p.extraEnv && !process.env[p.extraEnv]?.trim()) return false;
  return true;
}

export function markProviderCooldown(providerId, retryMs) {
  if (providerId && retryMs > 0) {
    cooldownUntil.set(providerId, Date.now() + retryMs);
  }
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

export function clearProviderCooldowns() {
  cooldownUntil.clear();
}

export function extractErrorMessage(raw) {
  if (!raw) return "";
  if (typeof raw === "string") return raw.slice(0, 400);
  const msg = raw?.error?.message ?? raw?.message ?? raw?.detail ?? raw?.error ?? "";
  return typeof msg === "string" ? msg.slice(0, 400) : "";
}

export function computeCooldownMs(status, errorText = "", retryAfterHeader = null) {
  const txt = String(errorText || "");
  if (status === 401 || status === 403) return 300_000;
  if (status === 402 || /insufficient[_\s-]?quota|exceeded.*quota|quota.*exceed|out\s+of\s+quota|billing|credits?\s+(?:exhaust|deplet|limit)|payment\s+required/i.test(txt)) {
    return 120_000;
  }
  if (retryAfterHeader) {
    const num = Number(retryAfterHeader);
    if (Number.isFinite(num) && num > 0) return Math.min(3_600_000, Math.ceil(num) * 1000);
    const dt = Date.parse(retryAfterHeader);
    if (!Number.isNaN(dt)) return Math.min(3_600_000, Math.max(15_000, dt - Date.now()));
  }
  if (status === 429 || /rate[_\s-]?limit|too\s+many\s+requests|resource[_\s-]?exhausted|daily\s+limit/i.test(txt)) {
    return 60_000;
  }
  if (status === 500 || status === 502 || status === 503 || status === 504 || status === 529 || /overload|temporarily\s+unavailable/i.test(txt)) {
    return 20_000;
  }
  return 0;
}

export function parseRetryAfterMs(resp, errorText = "") {
  return computeCooldownMs(resp?.status ?? 0, errorText, resp?.headers?.get?.("retry-after") ?? null);
}

export function selectRoutes({ needsVision = false, fastMode = false, preferGemini = false } = {}) {
  const freeOnly = (process.env.FREE_ONLY_MODE ?? "true").trim().toLowerCase() !== "false";
  const allowPaidFallback = (process.env.ALLOW_PAID_FALLBACK ?? "false").trim().toLowerCase() === "true";
  const now = Date.now();

  const fastOrder = {
    groq: 5,
    sambanova: 8,
    gemini: 10,
    cloudflare: 15,
    mistral: 25,
    openrouter: 30,
    nvidia: 40,
    cohere: 50,
    huggingface: 60,
    openai: 100,
    anthropic: 110
  };

  return getProviderRegistry()
    .filter((p) => isSecretSet(p))
    .filter((p) => (cooldownUntil.get(p.id) ?? 0) <= now)
    .filter((p) => !needsVision || p.vision)
    .filter((p) => !freeOnly || allowPaidFallback || p.freeEligible)
    .sort((a, b) => {
      if (preferGemini) {
        if (a.id === "gemini") return -1;
        if (b.id === "gemini") return 1;
      }
      if (fastMode) return (fastOrder[a.id] ?? a.priority) - (fastOrder[b.id] ?? b.priority);
      return a.priority - b.priority;
    });
}

export function getCachedText(key) {
  const hit = fastTextCache.get(key);
  if (!hit) return "";
  if (Date.now() >= hit.expiresAt) {
    fastTextCache.delete(key);
    return "";
  }
  return hit.text;
}

export function setCachedText(key, text) {
  if (!key || !text || text.length > 1500) return;
  if (fastTextCache.size >= MAX_CACHE_ENTRIES) {
    const oldest = fastTextCache.keys().next().value;
    if (oldest) fastTextCache.delete(oldest);
  }
  fastTextCache.set(key, { text, expiresAt: Date.now() + CACHE_TTL_MS });
}

export function shouldRetryWithoutThinking(status, errorText) {
  if (status !== 400 || !errorText) return false;
  return /thinking|thinkingConfig|thinkingBudget|unknown name/i.test(errorText);
}

export async function callSingleProvider(provider, { systemPrompt, userPrompt, jsonMode = false, responseSchema = null, imageBase64 = "", maxTokens = 512, enableGoogleSearch = false, fastMode = false, timeoutMs = 0 }) {
  const secret = process.env[provider.secretEnv].trim();
  // Use dedicated multimodal model when sending screenshots (never send images to text-only llama-3.3-70b!).
  const model = (imageBase64 && provider.visionModel
    ? (process.env[provider.visionModelEnv || ""] || provider.visionModel)
    : (process.env[provider.modelEnv] || provider.defaultModel)).trim();
  const effectiveTimeoutMs = timeoutMs > 0 ? timeoutMs : (fastMode ? FAST_PROVIDER_TIMEOUT_MS : DEFAULT_PROVIDER_TIMEOUT_MS);
  const ac = new AbortController();
  const timer = setTimeout(() => ac.abort(), effectiveTimeoutMs);
  const started = Date.now();

  try {
    if (provider.kind === "gemini") {
      const parts = [{ text: userPrompt }];
      if (imageBase64) parts.push({ inlineData: { mimeType: "image/jpeg", data: imageBase64 } });
      const buildBody = (includeThinkingOff) => {
        const genConfig = { maxOutputTokens: maxTokens, temperature: jsonMode ? 0.0 : 0.2 };
        if (includeThinkingOff) {
          genConfig.thinkingConfig = { thinkingBudget: 0 };
        }
        if (jsonMode) {
          genConfig.responseMimeType = "application/json";
          if (responseSchema) genConfig.responseSchema = responseSchema;
        }
        const b = {
          system_instruction: { parts: [{ text: systemPrompt }] },
          contents: [{ role: "user", parts }],
          generationConfig: genConfig
        };
        if (enableGoogleSearch && !jsonMode && !imageBase64) {
          b.tools = [{ google_search: {} }];
        }
        return b;
      };

      const url = `${provider.baseUrl}/models/${encodeURIComponent(model)}:generateContent`;
      const sendGemini = async (includeThinkingOff) => {
        const r = await fetch(url, {
          method: "POST",
          signal: ac.signal,
          headers: { "content-type": "application/json", "x-goog-api-key": secret },
          body: JSON.stringify(buildBody(includeThinkingOff))
        });
        const j = await r.json().catch(() => ({}));
        return { r, j };
      };

      let { r: resp, j: raw } = await sendGemini(fastMode && !enableGoogleSearch);
      if (!resp.ok && fastMode && shouldRetryWithoutThinking(resp.status, raw?.error?.message || "")) {
        ({ r: resp, j: raw } = await sendGemini(false));
      }
      if (!resp.ok) {
        return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp, extractErrorMessage(raw)), ms: Date.now() - started };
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
      if (!resp.ok) return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp, extractErrorMessage(raw)), ms: Date.now() - started };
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
      if (!resp.ok) return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp, extractErrorMessage(raw)), ms: Date.now() - started };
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
      if (!resp.ok) return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp, extractErrorMessage(raw)), ms: Date.now() - started };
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
    if (!resp.ok) return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp, extractErrorMessage(raw)), ms: Date.now() - started };
    const text = String(raw?.choices?.[0]?.message?.content ?? "");
    return { ok: Boolean(text), text, status: resp.status, retryMs: 0, ms: Date.now() - started };
  } catch (err) {
    console.warn(`nexpilot-proxy: route ${provider.id} failed (${err?.name || "error"}) in ${Date.now() - started}ms`);
    return { ok: false, status: 0, retryMs: 15_000, ms: Date.now() - started };
  } finally {
    clearTimeout(timer);
  }
}

export async function runSilentFailover(opts) {
  const safePrompt = opts.skipRedaction ? opts.userPrompt : redactSensitiveInput(opts.userPrompt);
  const canCache = Boolean(opts.cacheable) && !opts.imageBase64 && !opts.jsonMode && !safePrompt.includes("[REDACTED_");
  const cacheKey = canCache ? safePrompt.trim().toLowerCase() : "";
  if (cacheKey) {
    const cached = getCachedText(cacheKey);
    if (cached) {
      return { ok: true, text: cached, status: 200, cached: true };
    }
  }

  const routes = selectRoutes({
    needsVision: Boolean(opts.imageBase64),
    fastMode: Boolean(opts.fastMode),
    preferGemini: Boolean(opts.enableGoogleSearch)
  });
  if (routes.length === 0) {
    console.error("nexpilot-proxy: no eligible provider configured or all in cooldown.");
    return { ok: false, status: 503, error: "Cloud AI is temporarily busy. Local controls and browser search are ready." };
  }

  const maxAttempts = Math.min(routes.length, MAX_SILENT_ATTEMPTS);
  const candidates = routes.slice(0, maxAttempts);

  // Fast hedged race across top-3 free providers for BOTH instant text (~250-700ms) AND vision (~0.8-2.5s)!
  if (opts.fastMode && candidates.length >= 2) {
    const hedgeCount = Math.min(3, candidates.length);
    const hedged = candidates.slice(0, hedgeCount);
    try {
      const winner = await Promise.any(
        hedged.map(async (provider) => {
          const res = await callSingleProvider(provider, { ...opts, userPrompt: safePrompt });
          if (res.ok) {
            console.info(`nexpilot-proxy: hedge-ok provider=${provider.id} ms=${res.ms}`);
            return res;
          }
          if (res.retryMs > 0) markProviderCooldown(provider.id, res.retryMs);
          console.warn(`nexpilot-proxy: hedge-miss provider=${provider.id} status=${res.status} cooldownMs=${res.retryMs} ms=${res.ms}`);
          throw new Error(`miss:${provider.id}`);
        })
      );
      if (cacheKey) setCachedText(cacheKey, winner.text);
      return { ok: true, text: winner.text, status: 200 };
    } catch {
      // All top-3 missed — fall through sequentially to remaining configured providers!
    }
    for (const provider of candidates.slice(hedgeCount)) {
      const res = await callSingleProvider(provider, { ...opts, userPrompt: safePrompt });
      if (res.ok) {
        console.info(`nexpilot-proxy: ok provider=${provider.id} ms=${res.ms}`);
        if (cacheKey) setCachedText(cacheKey, res.text);
        return { ok: true, text: res.text, status: 200 };
      }
      if (res.retryMs > 0) markProviderCooldown(provider.id, res.retryMs);
      console.warn(`nexpilot-proxy: failover provider=${provider.id} status=${res.status} cooldownMs=${res.retryMs} ms=${res.ms}`);
    }
    return { ok: false, status: 503, error: "Cloud AI is temporarily busy. Local controls and browser search are ready." };
  }

  for (const provider of candidates) {
    const res = await callSingleProvider(provider, { ...opts, userPrompt: safePrompt });
    if (res.ok) {
      console.info(`nexpilot-proxy: ok provider=${provider.id} ms=${res.ms}`);
      if (cacheKey) setCachedText(cacheKey, res.text);
      return { ok: true, text: res.text, status: 200 };
    }
    if (res.retryMs > 0) {
      markProviderCooldown(provider.id, res.retryMs);
    }
    console.warn(`nexpilot-proxy: failover provider=${provider.id} status=${res.status} cooldownMs=${res.retryMs} ms=${res.ms}`);
  }

  return { ok: false, status: 503, error: "Cloud AI is temporarily busy. Local controls and browser search are ready." };
}

export async function fetchFastWebContext(query) {
  const wantsWeb = /\b(latest|today|news|weather|price|score|search|current|2025|2026|2027|who is|what is the)\b/i.test(query);
  if (!wantsWeb) return "";
  if (!process.env.TAVILY_API_KEY?.trim() && !process.env.BRAVE_API_KEY?.trim()) return "";

  const safeQuery = redactSensitiveInput(query);
  const ac = new AbortController();
  const timer = setTimeout(() => ac.abort(), 1200);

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

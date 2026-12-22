// NexPilot V13 — Unified Multi-Provider Cloud AI Gateway (Supabase Edge Function)
// Features: 11+ providers, FREE_ONLY_MODE by default, intelligent capability routing,
// Retry-After cooldown respect, privacy/PII redaction, atomic server-side quotas, and fallback.
import { authenticateUser, corsHeaders, extractJsonObject, jsonResp } from "../_shared/platform.ts";
import {
  getConfiguredProviderMap,
  invokeProviderAdapter,
  ModelRow,
  ProviderRow,
  redactSensitiveInput,
  selectCandidateRoutes
} from "../_shared/providers.ts";

async function routeAndExecute(
  admin: NonNullable<Awaited<ReturnType<typeof authenticateUser>>["admin"]>,
  userId: string,
  feature: string,
  intent: "chat" | "vision" | "plan" | "code" | "email",
  systemPrompt: string,
  userPrompt: string,
  jsonMode: boolean,
  freeOnlyMode: boolean,
  allowPaidFallback: boolean,
  redactionEnabled: boolean,
  preferredProvider?: string,
  preferredModel?: string,
  imageBase64?: string
) {
  const [{ data: providersData }, { data: modelsData }] = await Promise.all([
    admin.from("ai_providers").select("*").order("priority", { ascending: true }),
    admin.from("ai_models").select("*").eq("enabled", true).order("priority", { ascending: true })
  ]);

  const providers = (providersData ?? []) as ProviderRow[];
  const models = (modelsData ?? []) as ModelRow[];
  const routes = selectCandidateRoutes(providers, models, {
    intent,
    needsVision: Boolean(imageBase64),
    needsTools: intent === "plan",
    needsCode: intent === "code",
    freeOnlyMode,
    allowPaidFallback,
    preferredProvider,
    preferredModel
  });

  if (routes.length === 0) {
    return {
      ok: false,
      httpStatus: 503,
      error: freeOnlyMode
        ? "All eligible free-tier AI providers are currently unavailable or exhausted. Local desktop controls still work."
        : "No configured cloud AI provider matches this request."
    };
  }

  const safePrompt = redactionEnabled ? redactSensitiveInput(userPrompt) : userPrompt;
  let lastError = "All routed providers failed.";

  for (const route of routes.slice(0, 4)) {
    const res = await invokeProviderAdapter(route.provider, route.modelId, systemPrompt, safePrompt, jsonMode, imageBase64);
    await Promise.all([
      admin.rpc("record_provider_usage", {
        p_provider_id: route.provider.id,
        p_tokens: res.tokensEst,
        p_ok: res.ok,
        p_latency_ms: res.latencyMs,
        p_error: res.error ?? null,
        p_retry_after_sec: res.retryAfterSec
      }),
      admin.from("api_usage_logs").insert({
        user_id: userId,
        feature,
        provider: route.provider.id,
        model: route.modelId,
        tokens_est: res.tokensEst,
        latency_ms: res.latencyMs,
        ok: res.ok,
        error_code: res.ok ? null : (res.httpStatus ? `http_${res.httpStatus}` : "provider_error")
      })
    ]);

    if (res.ok) return { ok: true, httpStatus: 200, ...res };
    lastError = `${route.provider.display_name}: ${res.error}`;
  }

  return { ok: false, httpStatus: 502, error: lastError };
}

Deno.serve(async (req) => {
  if (req.method === "OPTIONS") return new Response("ok", { headers: corsHeaders });
  if (req.method !== "POST") return jsonResp({ ok: false, error: "Method not allowed." }, 405);

  const auth = await authenticateUser(req);
  if (auth.error) return auth.error;
  const { admin, user } = auth;

  let body: Record<string, unknown>;
  try { body = await req.json(); } catch { return jsonResp({ ok: false, error: "Invalid JSON body." }, 400); }

  const action = String(body?.action ?? "text").trim().toLowerCase();

  if (action === "delete_account") {
    const { error } = await admin.auth.admin.deleteUser(user.id);
    if (error) return jsonResp({ ok: false, error: error.message }, 500);
    return jsonResp({ ok: true, message: "Account deleted permanently." });
  }

  const { data: cfg } = await admin.from("platform_config").select("*").eq("id", 1).maybeSingle();
  const freeOnlyMode = cfg?.free_only_mode ?? true;
  const allowPaidFallback = cfg?.allow_paid_fallback ?? false;
  const redactionEnabled = cfg?.privacy_redaction_enabled ?? true;

  if (action === "quota") {
    const [{ data: q }, { data: provs }] = await Promise.all([
      admin.from("user_plans").select("*").eq("user_id", user.id).maybeSingle(),
      admin.from("ai_providers").select("*")
    ]);
    return jsonResp({
      ok: true,
      quota: q ?? { plan: "free", daily_limit: cfg?.default_daily_tasks ?? 10, used_today: 0 },
      freeOnlyMode,
      shutdown: cfg?.global_shutdown ?? false,
      providers: getConfiguredProviderMap((provs ?? []) as ProviderRow[])
    });
  }

  const feature =
    action === "vision" ? "vision"
    : action === "generate_blender" ? "code"
    : action === "voice_token" ? "voice"
    : "task";

  const estTokens = action === "vision" ? 1200 : action === "generate_blender" ? 1500 : 400;
  const { data: quota, error: qErr } = await admin.rpc("check_and_consume_quota", {
    p_user_id: user.id,
    p_feature: feature,
    p_tokens: estTokens
  });
  if (qErr) return jsonResp({ ok: false, error: "Quota check failed." }, 502);
  if (!quota?.allowed) return jsonResp({ ok: false, error: quota?.reason ?? "Quota exceeded.", quota }, quota?.httpStatus ?? 429);

  if (action === "voice_token") {
    const geminiKey = Deno.env.get("GEMINI_API_KEY")?.trim();
    const liveModel = String(quota.activeLiveModel ?? "gemini-live-1");
    if (!geminiKey) return jsonResp({ ok: false, error: "Real-time voice provider is not configured by the administrator." }, 503);
    const expireTime = new Date(Date.now() + 15 * 60 * 1000).toISOString();
    const resp = await fetch("https://generativelanguage.googleapis.com/v1beta/auth_tokens", {
      method: "POST",
      headers: { "content-type": "application/json", "x-goog-api-key": geminiKey },
      body: JSON.stringify({
        uses: 1,
        expireTime,
        bidiGenerateContentSetup: {
          model: liveModel.startsWith("models/") ? liveModel : `models/${liveModel}`,
          generationConfig: { responseModalities: ["AUDIO"] }
        }
      })
    });
    const raw = await resp.json().catch(() => ({}));
    if (!resp.ok || !raw?.name) return jsonResp({ ok: false, error: "Could not mint live voice token." }, 502);
    return jsonResp({ ok: true, token: raw.name, model: liveModel, quota });
  }

  const prefProvider = String(quota.activeProvider ?? "gemini");
  const prefModel = String(quota.activeTextModel ?? "");

  if (action === "vision") {
    const imageBase64 = String(body?.imageBase64 ?? "");
    const targetDescription = String(body?.targetDescription ?? "").slice(0, 300);
    if (!imageBase64 || imageBase64.length > 3_000_000 || !targetDescription)
      return jsonResp({ ok: false, error: "imageBase64 and targetDescription required." }, 400);
    const res = await routeAndExecute(
      admin, user.id, "vision", "vision",
      'Locate the exact UI target. Return ONLY JSON: {"found":boolean,"x":0..1000,"y":0..1000,"label":string,"isHighRisk":boolean}. Set isHighRisk=true for Send/Pay/Purchase/Delete permanently/passwords.',
      `Locate: ${targetDescription}`,
      true, freeOnlyMode, allowPaidFallback, redactionEnabled, prefProvider, String(quota.activeVisionModel ?? ""), imageBase64
    );
    if (!res.ok) return jsonResp({ ok: false, error: res.error }, res.httpStatus);
    const parsed = JSON.parse(extractJsonObject(res.text ?? "") || "{}");
    const rx = Number(parsed?.x ?? 0), ry = Number(parsed?.y ?? 0);
    return jsonResp({
      ok: true,
      found: parsed?.found === true,
      x: rx > 1 ? Math.min(1, Math.max(0, rx / 1000)) : Math.min(1, Math.max(0, rx)),
      y: ry > 1 ? Math.min(1, Math.max(0, ry / 1000)) : Math.min(1, Math.max(0, ry)),
      label: String(parsed?.label ?? ""),
      isHighRisk: parsed?.isHighRisk === true,
      providerUsed: res.providerId,
      modelUsed: res.modelId,
      quota
    });
  }

  if (action === "generate_blender") {
    const prompt = String(body?.prompt ?? "").trim().slice(0, 1500);
    const outputPath = String(body?.outputPath ?? "").trim().slice(0, 300);
    if (!prompt) return jsonResp({ ok: false, error: "prompt is required." }, 400);
    const res = await routeAndExecute(
      admin, user.id, "code", "code",
      'Write a clean, safe Blender 3.x/4.x Python script using ONLY `bpy` and `math`. FORBIDDEN: os, subprocess, urllib, requests, socket, eval, exec, __import__, ctypes, winreg, shutil.rmtree. Return ONLY JSON: {"script":"...","summary":"..."}.',
      `Create Blender scene: ${prompt}\nOutput path: ${outputPath}`,
      true, freeOnlyMode, allowPaidFallback, redactionEnabled, prefProvider, prefModel
    );
    if (!res.ok) return jsonResp({ ok: false, error: res.error }, res.httpStatus);
    const parsed = JSON.parse(extractJsonObject(res.text ?? "") || "{}");
    return jsonResp({ ok: true, script: String(parsed?.script ?? ""), summary: String(parsed?.summary ?? "Blender script ready."), providerUsed: res.providerId, modelUsed: res.modelId, quota });
  }

  if (action === "draft_email") {
    const instruction = String(body?.instruction ?? "").trim().slice(0, 1500);
    const contacts = String(body?.contacts ?? "No contacts.").slice(0, 1500);
    const res = await routeAndExecute(
      admin, user.id, "task", "email",
      'Draft an email for NexPilot. Return ONLY JSON: {"to":"","subject":"","body":""}. Translate Telugu instructions to English when asked. Never invent email addresses.',
      `Contacts: ${contacts}\nInstruction: ${instruction}`,
      true, freeOnlyMode, allowPaidFallback, false, prefProvider, prefModel
    );
    if (!res.ok) return jsonResp({ ok: false, error: res.error }, res.httpStatus);
    const parsed = JSON.parse(extractJsonObject(res.text ?? "") || "{}");
    return jsonResp({ ok: true, to: String(parsed?.to ?? ""), subject: String(parsed?.subject ?? ""), body: String(parsed?.body ?? ""), providerUsed: res.providerId, modelUsed: res.modelId, quota });
  }

  if (action === "plan") {
    const sys = String(body?.systemPrompt ?? "Return a single JSON action plan for NexPilot.").slice(0, 3000);
    const prompt = String(body?.prompt ?? "").slice(0, 4000);
    const res = await routeAndExecute(
      admin, user.id, "task", "plan", sys, prompt,
      true, freeOnlyMode, allowPaidFallback, redactionEnabled, prefProvider, prefModel
    );
    if (!res.ok) return jsonResp({ ok: false, error: res.error }, res.httpStatus);
    return jsonResp({ ok: true, text: res.text, providerUsed: res.providerId, modelUsed: res.modelId, quota });
  }

  const prompt = String(body?.prompt ?? "").trim().slice(0, 2000);
  if (!prompt) return jsonResp({ ok: false, error: "prompt is required." }, 400);
  let webCtx = "";
  const tavilyKey = Deno.env.get("TAVILY_API_KEY")?.trim();
  if (tavilyKey) {
    const tr = await fetch("https://api.tavily.com/search", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify({ api_key: tavilyKey, query: redactionEnabled ? redactSensitiveInput(prompt) : prompt, max_results: 3 })
    });
    if (tr.ok) {
      const td = await tr.json();
      const snips = (td?.results ?? []).slice(0, 3).map((r: { title?: string; content?: string }) => `- ${r.title}: ${r.content}`).join("\n");
      if (snips) webCtx = `\n\nWeb search results:\n${snips}`;
    }
  }
  const res = await routeAndExecute(
    admin, user.id, "task", "chat",
    "Reply concisely in ONE language matching the user (Telugu, English, Hindi, Tamil, Kannada, Malayalam, etc.) in plain spoken sentences.",
    prompt + webCtx,
    false, freeOnlyMode, allowPaidFallback, redactionEnabled, prefProvider, prefModel
  );
  if (!res.ok) return jsonResp({ ok: false, error: res.error }, res.httpStatus);
  return jsonResp({ ok: true, text: res.text, providerUsed: res.providerId, modelUsed: res.modelId, quota });
});

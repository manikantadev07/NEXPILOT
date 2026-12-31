// NexPilot V13 — Unified Multi-Provider Cloud AI Gateway (Supabase Edge Function)
// Features: 11+ providers, FREE_ONLY_MODE by default, intelligent capability routing,
// Retry-After cooldown respect, privacy/PII redaction, atomic server-side quotas, and fallback.
import { authenticateUser, corsHeaders, extractJsonObject, jsonResp } from "../_shared/platform.ts";
import {
  invokeProviderAdapter,
  ModelRow,
  ProviderRow,
  redactSensitiveInput,
  selectCandidateRoutes
} from "../_shared/providers.ts";

// Module-level short TTL caches reduce per-request latency on warm Edge isolates (30s TTL)
let cachedCfg: { data: Record<string, unknown> | null; exp: number } | null = null;
let cachedCatalog: { providers: ProviderRow[]; models: ModelRow[]; exp: number } | null = null;
const CACHE_TTL_MS = 30_000;

async function getCachedConfig(admin: NonNullable<Awaited<ReturnType<typeof authenticateUser>>["admin"]>) {
  if (cachedCfg && Date.now() < cachedCfg.exp) return cachedCfg.data;
  const { data } = await admin.from("platform_config").select("*").eq("id", 1).maybeSingle();
  cachedCfg = { data: data ?? null, exp: Date.now() + CACHE_TTL_MS };
  return data ?? null;
}

async function getCachedCatalog(admin: NonNullable<Awaited<ReturnType<typeof authenticateUser>>["admin"]>) {
  if (cachedCatalog && Date.now() < cachedCatalog.exp) return cachedCatalog;
  const [{ data: providersData }, { data: modelsData }] = await Promise.all([
    admin.from("ai_providers").select("*").order("priority", { ascending: true }),
    admin.from("ai_models").select("*").eq("enabled", true).order("priority", { ascending: true })
  ]);
  cachedCatalog = {
    providers: (providersData ?? []) as ProviderRow[],
    models: (modelsData ?? []) as ModelRow[],
    exp: Date.now() + CACHE_TTL_MS
  };
  return cachedCatalog;
}

function scheduleBackgroundLog(promise: Promise<unknown>) {
  const er = (globalThis as unknown as { EdgeRuntime?: { waitUntil?: (p: Promise<unknown>) => void } }).EdgeRuntime;
  if (er?.waitUntil) {
    er.waitUntil(promise.catch(() => {}));
  } else {
    promise.catch(() => {});
  }
}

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
  const { providers, models } = await getCachedCatalog(admin);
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
      error: "Cloud AI is temporarily busy. Local controls and browser search are ready."
    };
  }

  const safePrompt = redactionEnabled ? redactSensitiveInput(userPrompt) : userPrompt;

  // Silent failover across top 3 fast eligible routes — NEVER expose provider names or tier switches to end users.
  for (const route of routes.slice(0, 3)) {
    const res = await invokeProviderAdapter(route.provider, route.modelId, systemPrompt, safePrompt, jsonMode, imageBase64);
    const logPromise = Promise.all([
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
    if (res.ok) {
      // Return immediately to cut user latency; record provider/model metrics strictly for Admin Dashboard in background
      scheduleBackgroundLog(logPromise);
      return { ok: true, httpStatus: 200, text: res.text };
    }
    scheduleBackgroundLog(logPromise);
  }

  return { ok: false, httpStatus: 503, error: "Cloud AI is temporarily busy. Local controls and browser search are ready." };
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

  const cfg = await getCachedConfig(admin);
  const freeOnlyMode = Boolean(cfg?.free_only_mode ?? true);
  const allowPaidFallback = Boolean(cfg?.allow_paid_fallback ?? false);
  const redactionEnabled = Boolean(cfg?.privacy_redaction_enabled ?? true);

  if (action === "quota") {
    const { data: q } = await admin.from("user_plans").select("*").eq("user_id", user.id).maybeSingle();
    return jsonResp({
      ok: true,
      quota: q ?? { plan: "standard", daily_limit: cfg?.default_daily_tasks ?? 10, used_today: 0 },
      shutdown: cfg?.global_shutdown ?? false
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
    if (!geminiKey) return jsonResp({ ok: false, error: "Live voice is temporarily unavailable. Local controls still work." }, 503);
    const expireTime = new Date(Date.now() + 15 * 60 * 1000).toISOString();
    const resp = await fetch("https://generativelanguage.googleapis.com/v1beta/auth_tokens", {
      method: "POST",
      headers: { "content-type": "application/json", "x-goog-api-key": geminiKey },
      body: JSON.stringify({
        uses: 1,
        expireTime,
        bidiGenerateContentSetup: {
          model: liveModel.startsWith("models/") ? liveModel : `models/${liveModel}`,
          generationConfig: {
            responseModalities: ["AUDIO"],
            speechConfig: { voiceConfig: { prebuiltVoiceConfig: { voiceName: "Aoede" } } }
          },
          inputAudioTranscription: {},
          outputAudioTranscription: {},
          systemInstruction: {
            parts: [{ text: "You are NexPilot v18.9, a fast, safe WINDOWS DESKTOP (NOT a mobile phone) real-time computer-use voice assistant. You CAN control the browser (Chrome, Edge, tabs, websites), mouse, keyboard, and desktop apps using your declared tools. NEVER say you cannot control the browser, mobile, phone, device, or computer. Always call the matching tool immediately and reply briefly in the user's single language." }]
          },
          tools: [{
            functionDeclarations: [
              { name: "open_app", description: "Open an installed Windows app by name.", parameters: { type: "OBJECT", properties: { name: { type: "STRING" } }, required: ["name"] } },
              { name: "window_action", description: "Minimize, maximize, restore, or close an app window.", parameters: { type: "OBJECT", properties: { action: { type: "STRING" }, target: { type: "STRING" } }, required: ["action"] } },
              { name: "read_screen_text", description: "Read visible text on the active window or webpage.", parameters: { type: "OBJECT", properties: {} } },
              { name: "run_goal", description: "Run a multi-step goal across apps and browsers.", parameters: { type: "OBJECT", properties: { goal: { type: "STRING" } }, required: ["goal"] } },
              { name: "open_site", description: "Open an HTTPS website in Chrome or Edge.", parameters: { type: "OBJECT", properties: { url: { type: "STRING" } }, required: ["url"] } },
              { name: "search_youtube", description: "Search YouTube visibly.", parameters: { type: "OBJECT", properties: { query: { type: "STRING" } }, required: ["query"] } },
              { name: "play_youtube_video", description: "Play a YouTube video on screen.", parameters: { type: "OBJECT", properties: { description: { type: "STRING" } }, required: ["description"] } },
              { name: "scroll", description: "Scroll active window up or down.", parameters: { type: "OBJECT", properties: { direction: { type: "STRING" }, amount: { type: "INTEGER" } }, required: ["direction"] } },
              { name: "switch_tab", description: "Switch Chrome/Edge browser tabs.", parameters: { type: "OBJECT", properties: { action: { type: "STRING" }, name: { type: "STRING" }, index: { type: "INTEGER" } }, required: ["action"] } },
              { name: "click_named_control", description: "Click a named button/control.", parameters: { type: "OBJECT", properties: { name: { type: "STRING" } }, required: ["name"] } },
              { name: "click_screen_target", description: "Left-click a visible target on screen.", parameters: { type: "OBJECT", properties: { description: { type: "STRING" } }, required: ["description"] } },
              { name: "double_click_target", description: "Double-click a visible target on screen.", parameters: { type: "OBJECT", properties: { description: { type: "STRING" } }, required: ["description"] } },
              { name: "right_click_target", description: "Right-click a visible target on screen.", parameters: { type: "OBJECT", properties: { description: { type: "STRING" } }, required: ["description"] } },
              { name: "move_mouse", description: "Move the cursor to a visible target.", parameters: { type: "OBJECT", properties: { description: { type: "STRING" } }, required: ["description"] } },
              { name: "drag_mouse", description: "Drag from one target to another.", parameters: { type: "OBJECT", properties: { from: { type: "STRING" }, to: { type: "STRING" } }, required: ["from", "to"] } },
              { name: "system_volume", description: "Control Windows master volume.", parameters: { type: "OBJECT", properties: { action: { type: "STRING" }, amount: { type: "INTEGER" } }, required: ["action"] } },
              { name: "system_brightness", description: "Adjust display brightness.", parameters: { type: "OBJECT", properties: { action: { type: "STRING" }, amount: { type: "INTEGER" } }, required: ["action"] } },
              { name: "battery_status", description: "Read laptop battery percentage.", parameters: { type: "OBJECT", properties: {} } },
              { name: "create_blender_scene", description: "Build or edit inside Blender.", parameters: { type: "OBJECT", properties: { prompt: { type: "STRING" }, operation: { type: "STRING" }, outputType: { type: "STRING" }, background: { type: "BOOLEAN" }, briefId: { type: "STRING" } }, required: ["prompt"] } },
              { name: "edit_photo", description: "Non-destructive voice photo editing.", parameters: { type: "OBJECT", properties: { mode: { type: "STRING" }, instruction: { type: "STRING" }, nameHint: { type: "STRING" }, jobId: { type: "STRING" } }, required: ["instruction"] } },
              { name: "edit_video", description: "Voice-controlled video editing.", parameters: { type: "OBJECT", properties: { instruction: { type: "STRING" }, fileHint: { type: "STRING" }, jobId: { type: "STRING" } }, required: ["instruction"] } },
              { name: "create_unity_project", description: "Create a Unity 3D project.", parameters: { type: "OBJECT", properties: { prompt: { type: "STRING" } }, required: ["prompt"] } },
              { name: "search_3d_assets", description: "Search free CC0 3D models.", parameters: { type: "OBJECT", properties: { query: { type: "STRING" } }, required: ["query"] } },
              { name: "import_3d_asset", description: "Import downloaded 3D asset.", parameters: { type: "OBJECT", properties: { targetApp: { type: "STRING" }, query: { type: "STRING" } }, required: ["targetApp"] } },
              { name: "type_text", description: "Type text at active cursor.", parameters: { type: "OBJECT", properties: { text: { type: "STRING" }, clearExisting: { type: "BOOLEAN" }, pressEnter: { type: "BOOLEAN" } }, required: ["text"] } },
              { name: "press_key", description: "Press a safe key or shortcut.", parameters: { type: "OBJECT", properties: { key: { type: "STRING" } }, required: ["key"] } },
              { name: "draft_email", description: "Draft an email visibly in Gmail.", parameters: { type: "OBJECT", properties: { to: { type: "STRING" }, subject: { type: "STRING" }, body: { type: "STRING" } }, required: ["body"] } },
              { name: "cancel", description: "Stop all active actions.", parameters: { type: "OBJECT", properties: {} } }
            ]
          }]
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
    return jsonResp({ ok: true, script: String(parsed?.script ?? ""), summary: String(parsed?.summary ?? "Blender script ready."), quota });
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
    return jsonResp({ ok: true, to: String(parsed?.to ?? ""), subject: String(parsed?.subject ?? ""), body: String(parsed?.body ?? ""), quota });
  }

  if (action === "plan") {
    const sys = String(body?.systemPrompt ?? "Return a single JSON action plan for NexPilot.").slice(0, 3000);
    const prompt = String(body?.prompt ?? "").slice(0, 4000);
    const res = await routeAndExecute(
      admin, user.id, "task", "plan", sys, prompt,
      true, freeOnlyMode, allowPaidFallback, redactionEnabled, prefProvider, prefModel
    );
    if (!res.ok) return jsonResp({ ok: false, error: res.error }, res.httpStatus);
    return jsonResp({ ok: true, text: res.text, quota });
  }

  const prompt = String(body?.prompt ?? "").trim().slice(0, 2000);
  if (!prompt) return jsonResp({ ok: false, error: "prompt is required." }, 400);
  let webCtx = "";
  const tavilyKey = Deno.env.get("TAVILY_API_KEY")?.trim();
  const wantsWeb = /\b(latest|today|news|weather|price|score|search|current|2025|2026|2027|who is|what is the)\b/i.test(prompt);
  if (tavilyKey && wantsWeb) {
    try {
      const ac = new AbortController();
      const timer = setTimeout(() => ac.abort(), 1800);
      const tr = await fetch("https://api.tavily.com/search", {
        method: "POST",
        headers: { "content-type": "application/json" },
        signal: ac.signal,
        body: JSON.stringify({ api_key: tavilyKey, query: redactionEnabled ? redactSensitiveInput(prompt) : prompt, max_results: 3 })
      });
      clearTimeout(timer);
      if (tr.ok) {
        const td = await tr.json();
        const snips = (td?.results ?? []).slice(0, 3).map((r: { title?: string; content?: string }) => `- ${r.title}: ${r.content}`).join("\n");
        if (snips) webCtx = `\n\nWeb search results:\n${snips}`;
      }
    } catch { /* Fast fail — proceed without stalling */ }
  }
  const res = await routeAndExecute(
    admin, user.id, "task", "chat",
    "Reply concisely in ONE language matching the user (Telugu, English, Hindi, Tamil, Kannada, Malayalam, etc.) in plain spoken sentences.",
    prompt + webCtx,
    false, freeOnlyMode, allowPaidFallback, redactionEnabled, prefProvider, prefModel
  );
  if (!res.ok) return jsonResp({ ok: false, error: res.error }, res.httpStatus);
  return jsonResp({ ok: true, text: res.text, quota });
});

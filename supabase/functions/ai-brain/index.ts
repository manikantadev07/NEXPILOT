// NexPilot V12 — Centralized Online AI Brain (Supabase Edge Function)
// Deploy: npx supabase functions deploy ai-brain
// Required Secrets: GEMINI_API_KEY (and optional GROQ_API_KEY, OPENROUTER_API_KEY, OPENAI_API_KEY, ANTHROPIC_API_KEY, TAVILY_API_KEY, BRAVE_API_KEY)
import {
  authenticateUser,
  corsHeaders,
  extractGeminiText,
  extractJsonObject,
  getConfiguredProviders,
  jsonResp
} from "../_shared/platform.ts";

async function callProviderText(
  provider: string,
  model: string,
  systemPrompt: string,
  userPrompt: string,
  jsonMode: boolean,
  imageBase64?: string
): Promise<{ ok: boolean; text: string; error?: string; providerUsed: string; modelUsed: string }> {
  const geminiKey = Deno.env.get("GEMINI_API_KEY")?.trim();
  const groqKey = Deno.env.get("GROQ_API_KEY")?.trim();
  const openRouterKey = Deno.env.get("OPENROUTER_API_KEY")?.trim();
  const openAiKey = Deno.env.get("OPENAI_API_KEY")?.trim();

  // Preferred Gemini first (supports text, JSON, multimodal vision)
  if ((provider === "gemini" || !groqKey) && geminiKey) {
    const m = model || "gemini-helium";
    const parts: Array<Record<string, unknown>> = [{ text: userPrompt }];
    if (imageBase64) parts.push({ inlineData: { mimeType: "image/jpeg", data: imageBase64 } });
    const genCfg: Record<string, unknown> = { maxOutputTokens: 1024, temperature: jsonMode ? 0.0 : 0.2 };
    if (jsonMode) genCfg.responseMimeType = "application/json";
    const resp = await fetch(
      `https://generativelanguage.googleapis.com/v1beta/models/${encodeURIComponent(m)}:generateContent`,
      {
        method: "POST",
        headers: { "content-type": "application/json", "x-goog-api-key": geminiKey },
        body: JSON.stringify({
          system_instruction: { parts: [{ text: systemPrompt }] },
          contents: [{ role: "user", parts }],
          generationConfig: genCfg
        })
      }
    );
    if (resp.ok) {
      const data = await resp.json();
      return { ok: true, text: extractGeminiText(data), providerUsed: "gemini", modelUsed: m };
    }
  }

  // Fallback to Groq free tier (text / planning / JSON — non-vision)
  if (!imageBase64 && groqKey) {
    const resp = await fetch("https://api.groq.com/openai/v1/chat/completions", {
      method: "POST",
      headers: { "content-type": "application/json", Authorization: `Bearer ${groqKey}` },
      body: JSON.stringify({
        model: "llama-3.3-70b-versatile",
        messages: [
          { role: "system", content: systemPrompt },
          { role: "user", content: userPrompt }
        ],
        max_tokens: 900,
        temperature: jsonMode ? 0.0 : 0.2
      })
    });
    if (resp.ok) {
      const data = await resp.json();
      return {
        ok: true,
        text: data?.choices?.[0]?.message?.content ?? "",
        providerUsed: "groq",
        modelUsed: "llama-3.3-70b-versatile"
      };
    }
  }

  // Fallback to OpenRouter / OpenAI if configured by admin
  const compatUrl = openRouterKey
    ? "https://openrouter.ai/api/v1/chat/completions"
    : openAiKey
    ? "https://api.openai.com/v1/chat/completions"
    : "";
  const compatKey = openRouterKey || openAiKey || "";
  const compatModel = openRouterKey ? "openai/gpt-4o-mini" : "gpt-4o-mini";
  if (compatUrl && compatKey) {
    const userContent = imageBase64
      ? [
          { type: "text", text: userPrompt },
          { type: "image_url", image_url: { url: `data:image/jpeg;base64,${imageBase64}` } }
        ]
      : userPrompt;
    const resp = await fetch(compatUrl, {
      method: "POST",
      headers: { "content-type": "application/json", Authorization: `Bearer ${compatKey}` },
      body: JSON.stringify({
        model: compatModel,
        messages: [
          { role: "system", content: systemPrompt },
          { role: "user", content: userContent }
        ],
        max_tokens: 900,
        temperature: jsonMode ? 0.0 : 0.2
      })
    });
    if (resp.ok) {
      const data = await resp.json();
      return {
        ok: true,
        text: data?.choices?.[0]?.message?.content ?? "",
        providerUsed: openRouterKey ? "openrouter" : "openai",
        modelUsed: compatModel
      };
    }
  }

  return { ok: false, text: "", error: "No configured cloud AI provider succeeded.", providerUsed: provider, modelUsed: model };
}

Deno.serve(async (req) => {
  if (req.method === "OPTIONS") return new Response("ok", { headers: corsHeaders });
  if (req.method !== "POST") return jsonResp({ ok: false, error: "Method not allowed." }, 405);

  const auth = await authenticateUser(req);
  if (auth.error) return auth.error;
  const { admin, user } = auth;

  let body: Record<string, unknown>;
  try {
    body = await req.json();
  } catch {
    return jsonResp({ ok: false, error: "Invalid JSON body." }, 400);
  }

  const action = String(body?.action ?? "text").trim().toLowerCase();

  // Authenticated self-service account deletion (uses server-only service_role key)
  if (action === "delete_account") {
    const { error } = await admin.auth.admin.deleteUser(user.id);
    if (error) return jsonResp({ ok: false, error: error.message }, 500);
    return jsonResp({ ok: true, message: "Account deleted permanently." });
  }

  // Quota check endpoint (no AI cost!)
  if (action === "quota") {
    const { data } = await admin.from("user_plans").select("*").eq("user_id", user.id).maybeSingle();
    const { data: cfg } = await admin.from("platform_config").select("global_shutdown,active_provider,active_text_model").eq("id", 1).maybeSingle();
    return jsonResp({ ok: true, quota: data ?? { plan: "free", daily_limit: 10, used_today: 0 }, shutdown: cfg?.global_shutdown ?? false, providers: getConfiguredProviders() });
  }

  // Map action to quota feature bucket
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
  if (!quota?.allowed) {
    return jsonResp({ ok: false, error: quota?.reason ?? "Quota exceeded.", quota }, quota?.httpStatus ?? 429);
  }

  const startMs = Date.now();
  const provider = String(quota.activeProvider ?? "gemini");
  const textModel = String(quota.activeTextModel ?? "gemini-helium");
  const visionModel = String(quota.activeVisionModel ?? "gemini-helium");
  const liveModel = String(quota.activeLiveModel ?? "gemini-live-1");

  try {
    if (action === "voice_token") {
      const geminiKey = Deno.env.get("GEMINI_API_KEY")?.trim();
      if (!geminiKey) return jsonResp({ ok: false, error: "Live voice is not configured by the administrator." }, 503);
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
      if (!resp.ok || !raw?.name) {
        await admin.from("api_usage_logs").insert({ user_id: user.id, feature, provider: "gemini", model: liveModel, latency_ms: Date.now() - startMs, ok: false, error_code: `http_${resp.status}` });
        return jsonResp({ ok: false, error: "Could not mint voice session token." }, 502);
      }
      await admin.from("api_usage_logs").insert({ user_id: user.id, feature, provider: "gemini", model: liveModel, tokens_est: 0, latency_ms: Date.now() - startMs, ok: true });
      return jsonResp({ ok: true, token: raw.name, model: liveModel, quota });
    }

    if (action === "vision") {
      const imageBase64 = String(body?.imageBase64 ?? "");
      const targetDescription = String(body?.targetDescription ?? "").slice(0, 300);
      if (!imageBase64 || imageBase64.length > 3_000_000 || !targetDescription)
        return jsonResp({ ok: false, error: "imageBase64 and targetDescription required." }, 400);
      const sys = "Locate the exact UI target. Return ONLY JSON: {\"found\":boolean,\"x\":0..1000,\"y\":0..1000,\"label\":string,\"isHighRisk\":boolean}. Set isHighRisk=true for Send/Pay/Purchase/Delete permanently/passwords.";
      const res = await callProviderText(provider, visionModel, sys, `Locate: ${targetDescription}`, true, imageBase64);
      await admin.from("api_usage_logs").insert({ user_id: user.id, feature, provider: res.providerUsed, model: res.modelUsed, tokens_est: estTokens, latency_ms: Date.now() - startMs, ok: res.ok, error_code: res.ok ? null : "provider_error" });
      if (!res.ok) return jsonResp({ ok: false, error: res.error }, 502);
      const parsed = JSON.parse(extractJsonObject(res.text) || "{}");
      const rx = Number(parsed?.x ?? 0);
      const ry = Number(parsed?.y ?? 0);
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
      const instruction = String(body?.prompt ?? "").trim().slice(0, 1500);
      const outputPath = String(body?.outputPath ?? "").trim().slice(0, 300);
      if (!instruction) return jsonResp({ ok: false, error: "prompt is required." }, 400);
      const sys =
        "Write a clean, safe, self-contained Blender 3.x/4.x Python script using ONLY `bpy` and `math`. " +
        "FORBIDDEN: os.system, subprocess, urllib, requests, socket, eval, exec, __import__, ctypes, winreg, shutil.rmtree. " +
        "Return ONLY JSON: {\"script\":\"...\",\"summary\":\"...\"}. " +
        "Save rendered output to the requested output path if provided.";
      const res = await callProviderText(provider, textModel, sys, `Create Blender scene: ${instruction}\nOutput path: ${outputPath}`, true);
      await admin.from("api_usage_logs").insert({ user_id: user.id, feature, provider: res.providerUsed, model: res.modelUsed, tokens_est: estTokens, latency_ms: Date.now() - startMs, ok: res.ok, error_code: res.ok ? null : "provider_error" });
      if (!res.ok) return jsonResp({ ok: false, error: res.error }, 502);
      const parsed = JSON.parse(extractJsonObject(res.text) || "{}");
      return jsonResp({ ok: true, script: String(parsed?.script ?? ""), summary: String(parsed?.summary ?? "Blender script generated."), quota });
    }

    if (action === "draft_email") {
      const instruction = String(body?.instruction ?? "").trim().slice(0, 1500);
      const contacts = String(body?.contacts ?? "No contacts.").slice(0, 1500);
      const sys = "Draft an email for NexPilot. Return ONLY JSON: {\"to\":\"\",\"subject\":\"\",\"body\":\"\"}. Translate Telugu instructions to natural English when asked. Never invent emails.";
      const res = await callProviderText(provider, textModel, sys, `Contacts: ${contacts}\nInstruction: ${instruction}`, true);
      await admin.from("api_usage_logs").insert({ user_id: user.id, feature, provider: res.providerUsed, model: res.modelUsed, tokens_est: estTokens, latency_ms: Date.now() - startMs, ok: res.ok, error_code: res.ok ? null : "provider_error" });
      if (!res.ok) return jsonResp({ ok: false, error: res.error }, 502);
      const parsed = JSON.parse(extractJsonObject(res.text) || "{}");
      return jsonResp({ ok: true, to: String(parsed?.to ?? ""), subject: String(parsed?.subject ?? ""), body: String(parsed?.body ?? ""), quota });
    }

    if (action === "plan") {
      const sys = String(body?.systemPrompt ?? "Return a single JSON action plan for NexPilot.").slice(0, 3000);
      const prompt = String(body?.prompt ?? "").slice(0, 4000);
      const res = await callProviderText(provider, textModel, sys, prompt, true);
      await admin.from("api_usage_logs").insert({ user_id: user.id, feature, provider: res.providerUsed, model: res.modelUsed, tokens_est: estTokens, latency_ms: Date.now() - startMs, ok: res.ok, error_code: res.ok ? null : "provider_error" });
      if (!res.ok) return jsonResp({ ok: false, error: res.error }, 502);
      return jsonResp({ ok: true, text: res.text, quota });
    }

    // Default: concise multilingual Q&A (optional server-side Tavily/Brave web grounding!)
    const prompt = String(body?.prompt ?? "").trim().slice(0, 2000);
    if (!prompt) return jsonResp({ ok: false, error: "prompt is required." }, 400);
    let webCtx = "";
    const tavilyKey = Deno.env.get("TAVILY_API_KEY")?.trim();
    if (tavilyKey) {
      const tr = await fetch("https://api.tavily.com/search", {
        method: "POST",
        headers: { "content-type": "application/json" },
        body: JSON.stringify({ api_key: tavilyKey, query: prompt, max_results: 3 })
      });
      if (tr.ok) {
        const td = await tr.json();
        const snips = (td?.results ?? []).slice(0, 3).map((r: { title?: string; content?: string }) => `- ${r.title}: ${r.content}`).join("\n");
        if (snips) webCtx = `\n\nWeb search results:\n${snips}`;
      }
    }
    const sys = "Reply concisely in ONE language matching the user (Telugu, English, Hindi, Tamil, Kannada, Malayalam, etc.) in plain spoken sentences.";
    const res = await callProviderText(provider, textModel, sys, prompt + webCtx, false);
    await admin.from("api_usage_logs").insert({ user_id: user.id, feature, provider: res.providerUsed, model: res.modelUsed, tokens_est: estTokens, latency_ms: Date.now() - startMs, ok: res.ok, error_code: res.ok ? null : "provider_error" });
    if (!res.ok) return jsonResp({ ok: false, error: res.error }, 502);
    return jsonResp({ ok: true, text: res.text, quota });
  } catch (err) {
    await admin.from("api_usage_logs").insert({ user_id: user.id, feature, provider, model: textModel, latency_ms: Date.now() - startMs, ok: false, error_code: "exception" });
    console.error("ai-brain error:", err);
    return jsonResp({ ok: false, error: "Central AI brain request failed." }, 502);
  }
});

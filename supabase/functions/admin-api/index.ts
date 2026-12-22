// NexPilot V13 — Admin-Only Management API (Supabase Edge Function)
// Permissions strictly enforced on backend via public.admin_users!
import { authenticateUser, corsHeaders, isAdminUser, jsonResp } from "../_shared/platform.ts";
import { discoverModelsFromProvider, getConfiguredProviderMap, ProviderRow } from "../_shared/providers.ts";

Deno.serve(async (req) => {
  if (req.method === "OPTIONS") return new Response("ok", { headers: corsHeaders });
  const auth = await authenticateUser(req);
  if (auth.error) return auth.error;
  const { admin, user } = auth;

  if (!(await isAdminUser(admin, user.id))) {
    return jsonResp({ ok: false, error: "Forbidden: administrator privileges required." }, 403);
  }

  let body: Record<string, unknown> = {};
  if (req.method === "POST") {
    try { body = await req.json(); } catch { return jsonResp({ ok: false, error: "Invalid JSON." }, 400); }
  }
  const route = String(body?.route ?? "stats").toLowerCase();

  if (route === "stats") {
    const [{ data: cfg }, { data: plans }, { data: logs }, { data: providers }, { data: models }] = await Promise.all([
      admin.from("platform_config").select("*").eq("id", 1).maybeSingle(),
      admin.from("user_plans").select("*").order("updated_at", { ascending: false }).limit(200),
      admin.from("api_usage_logs").select("*").order("created_at", { ascending: false }).limit(60),
      admin.from("ai_providers").select("*").order("priority", { ascending: true }),
      admin.from("ai_models").select("*").order("priority", { ascending: true })
    ]);
    const today = new Date().toISOString().slice(0, 10);
    const allPlans = plans ?? [];
    const provList = (providers ?? []) as ProviderRow[];
    const activeToday = allPlans.filter((p) => p.quota_date === today && (p.used_today + p.used_vision_today + p.used_code_today + p.used_voice_today) > 0).length;
    const tokensToday = allPlans.filter((p) => p.quota_date === today).reduce((s, p) => s + (p.used_tokens_today ?? 0), 0);
    return jsonResp({
      ok: true,
      config: cfg,
      configuredSecrets: getConfiguredProviderMap(provList),
      providers: provList,
      models: models ?? [],
      stats: {
        totalUsers: allPlans.length,
        activeToday,
        tasksToday: allPlans.filter((p) => p.quota_date === today).reduce((s, p) => s + (p.used_today ?? 0), 0),
        visionToday: allPlans.filter((p) => p.quota_date === today).reduce((s, p) => s + (p.used_vision_today ?? 0), 0),
        codeToday: allPlans.filter((p) => p.quota_date === today).reduce((s, p) => s + (p.used_code_today ?? 0), 0),
        voiceToday: allPlans.filter((p) => p.quota_date === today).reduce((s, p) => s + (p.used_voice_today ?? 0), 0),
        tokensToday,
        recentErrors: (logs ?? []).filter((l) => !l.ok).length
      },
      users: allPlans,
      recentLogs: logs ?? []
    });
  }

  if (route === "update_config" && req.method === "POST") {
    const patch: Record<string, unknown> = { updated_at: new Date().toISOString() };
    for (const k of ["global_shutdown", "free_only_mode", "allow_paid_fallback", "privacy_redaction_enabled"])
      if (typeof body[k] === "boolean") patch[k] = body[k];
    for (const k of ["active_provider", "active_text_model", "active_vision_model", "active_live_model"])
      if (typeof body[k] === "string" && (body[k] as string).trim()) patch[k] = (body[k] as string).trim();
    for (const k of ["default_daily_tasks", "default_daily_vision", "default_daily_code", "default_daily_voice", "default_daily_tokens", "global_daily_tasks", "global_daily_vision", "global_daily_code", "max_concurrent_tasks"])
      if (Number.isInteger(body[k]) && (body[k] as number) >= 0) patch[k] = body[k];
    const { data, error } = await admin.from("platform_config").update(patch).eq("id", 1).select("*").single();
    if (error) return jsonResp({ ok: false, error: error.message }, 400);
    return jsonResp({ ok: true, config: data });
  }

  if (route === "update_provider" && req.method === "POST") {
    const id = String(body?.id ?? "").trim();
    if (!id) return jsonResp({ ok: false, error: "provider id required." }, 400);
    const patch: Record<string, unknown> = { updated_at: new Date().toISOString() };
    if (typeof body.enabled === "boolean") patch.enabled = body.enabled;
    if (typeof body.free_only_eligible === "boolean") patch.free_only_eligible = body.free_only_eligible;
    if (Number.isInteger(body.priority)) patch.priority = body.priority;
    if (Number.isInteger(body.rpd_limit) && (body.rpd_limit as number) >= 0) patch.rpd_limit = body.rpd_limit;
    const { data, error } = await admin.from("ai_providers").update(patch).eq("id", id).select("*").single();
    if (error) return jsonResp({ ok: false, error: error.message }, 400);
    return jsonResp({ ok: true, provider: data });
  }

  if (route === "discover_models" && req.method === "POST") {
    const id = String(body?.id ?? "").trim();
    const { data: prov } = await admin.from("ai_providers").select("*").eq("id", id).maybeSingle();
    if (!prov) return jsonResp({ ok: false, error: "Provider not found." }, 404);
    const res = await discoverModelsFromProvider(prov as ProviderRow);
    return jsonResp(res, res.ok ? 200 : 502);
  }

  if (route === "update_user" && req.method === "POST") {
    const targetUserId = String(body?.user_id ?? "").trim();
    if (!targetUserId) return jsonResp({ ok: false, error: "user_id required." }, 400);
    const patch: Record<string, unknown> = { updated_at: new Date().toISOString() };
    if (typeof body.is_blocked === "boolean") patch.is_blocked = body.is_blocked;
    if (body.plan === "free" || body.plan === "pro") patch.plan = body.plan;
    for (const k of ["daily_limit", "daily_vision_limit", "daily_code_limit", "daily_voice_limit", "daily_token_limit"])
      if (Number.isInteger(body[k]) && (body[k] as number) >= 0) patch[k] = body[k];
    const { data, error } = await admin.from("user_plans").update(patch).eq("user_id", targetUserId).select("*").single();
    if (error) return jsonResp({ ok: false, error: error.message }, 400);
    return jsonResp({ ok: true, user: data });
  }

  return jsonResp({ ok: false, error: "Unknown route." }, 404);
});

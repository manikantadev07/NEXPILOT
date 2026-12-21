// Shared utilities for NexPilot V12 Supabase Edge Functions (Deno / TypeScript)
import { createClient } from "https://esm.sh/@supabase/supabase-js@2";

export const corsHeaders = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, x-client-info, apikey, content-type",
  "Access-Control-Allow-Methods": "GET, POST, OPTIONS"
};

export function jsonResp(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: {
      ...corsHeaders,
      "Content-Type": "application/json; charset=utf-8",
      "Cache-Control": "no-store",
      "X-Content-Type-Options": "nosniff"
    }
  });
}

export function getAdminClient() {
  const url = Deno.env.get("SUPABASE_URL") ?? "";
  const serviceKey = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY") ?? "";
  if (!url || !serviceKey) return null;
  return createClient(url, serviceKey, { auth: { persistSession: false } });
}

export async function authenticateUser(req: Request) {
  const admin = getAdminClient();
  if (!admin) return { error: jsonResp({ ok: false, error: "Supabase backend secrets missing." }, 503) };
  const authHeader = req.headers.get("authorization") ?? "";
  const token = authHeader.toLowerCase().startsWith("bearer ") ? authHeader.slice(7).trim() : "";
  if (!token) return { error: jsonResp({ ok: false, error: "Sign in required." }, 401) };
  const { data, error } = await admin.auth.getUser(token);
  if (error || !data?.user) return { error: jsonResp({ ok: false, error: "Invalid or expired session." }, 401) };
  return { admin, user: data.user, token, error: null };
}

export async function isAdminUser(admin: ReturnType<typeof createClient>, userId: string) {
  const { data } = await admin.from("admin_users").select("user_id").eq("user_id", userId).maybeSingle();
  return Boolean(data?.user_id);
}

export function getConfiguredProviders() {
  return {
    gemini: Boolean(Deno.env.get("GEMINI_API_KEY")?.trim()),
    groq: Boolean(Deno.env.get("GROQ_API_KEY")?.trim()),
    openrouter: Boolean(Deno.env.get("OPENROUTER_API_KEY")?.trim()),
    openai: Boolean(Deno.env.get("OPENAI_API_KEY")?.trim()),
    anthropic: Boolean(Deno.env.get("ANTHROPIC_API_KEY")?.trim()),
    tavily: Boolean(Deno.env.get("TAVILY_API_KEY")?.trim()),
    brave: Boolean(Deno.env.get("BRAVE_API_KEY")?.trim())
  };
}

export function extractGeminiText(raw: Record<string, unknown>): string {
  const cands = (raw as { candidates?: Array<{ content?: { parts?: Array<{ text?: string; thought?: boolean }> } }> })?.candidates;
  const parts = cands?.[0]?.content?.parts;
  if (!Array.isArray(parts)) return "";
  return parts.filter((p) => !p.thought && typeof p.text === "string").map((p) => p.text).join("");
}

export function extractJsonObject(raw: string): string {
  const s = (raw ?? "").trim();
  const i = s.indexOf("{");
  const j = s.lastIndexOf("}");
  return i >= 0 && j > i ? s.slice(i, j + 1) : "";
}

import crypto from "node:crypto";

// Best-effort per-instance limiter (pair with Vercel Firewall WAF rate limits for strict global limits).
const buckets = new Map();

export function jsonResponse(body, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: {
      "content-type": "application/json; charset=utf-8",
      "cache-control": "no-store",
      "x-content-type-options": "nosniff"
    }
  });
}

export function verifyProxyRequest(request, maxPerMinute = 45, options = {}) {
  const configuredToken = process.env.NEXPILOT_PROXY_TOKEN?.trim();
  if (!configuredToken) {
    console.error("nexpilot-proxy: NEXPILOT_PROXY_TOKEN is not configured (fail-closed).");
    return jsonResponse({ ok: false, error: "Proxy is not fully configured on the server." }, 503);
  }

  const supplied = request.headers.get("x-nexpilot-token")?.trim() ?? "";
  const a = Buffer.from(configuredToken, "utf8");
  const b = Buffer.from(supplied, "utf8");
  if (a.length !== b.length || !crypto.timingSafeEqual(a, b)) {
    return jsonResponse({ ok: false, error: "Unauthorized." }, 401);
  }

  if (options.requireGemini && !process.env.GEMINI_API_KEY?.trim()) {
    console.error("nexpilot-proxy: GEMINI_API_KEY is not configured for live voice token.");
    return jsonResponse({ ok: false, error: "Live voice is temporarily unavailable." }, 503);
  }

  const ip = request.headers.get("x-forwarded-for")?.split(",")[0]?.trim() || "unknown";
  const now = Date.now();
  const cur = buckets.get(ip);
  if (!cur || now >= cur.resetAt) {
    buckets.set(ip, { count: 1, resetAt: now + 60_000 });
  } else {
    cur.count += 1;
    if (cur.count > maxPerMinute) {
      return jsonResponse({ ok: false, error: "Too many requests. Please wait a moment." }, 429);
    }
  }
  return null;
}

export function redactSensitiveInput(input) {
  if (!input) return "";
  return String(input)
    .replace(/\b(AIza[0-9A-Za-z\-_]{20,}|sk-[0-9A-Za-z\-_]{20,}|gsk_[0-9A-Za-z]{20,}|hf_[0-9A-Za-z]{20,}|ghp_[0-9A-Za-z]{20,}|github_pat_[0-9A-Za-z_]{20,}|AKIA[0-9A-Z]{16})\b/g, "[REDACTED_KEY]")
    .replace(/(password|passwd|pwd|otp|pin|secret)\s*[:=]\s*\S+/gi, "$1=[REDACTED]")
    .replace(/\b(?:\d[ -]*?){13,16}\b/g, "[REDACTED_CARD]")
    .replace(/(?<!\d)(?:\+?\d{1,3}[\s-]?)?[6-9]\d{9}(?!\d)/g, "[REDACTED_PHONE]");
}

export function extractCandidateText(rawJson) {
  const parts = rawJson?.candidates?.[0]?.content?.parts;
  if (!Array.isArray(parts)) return "";
  return parts
    .filter((p) => !p.thought && typeof p.text === "string")
    .map((p) => p.text)
    .join("");
}

export function extractJsonObject(raw) {
  const trimmed = String(raw ?? "").trim();
  const start = trimmed.indexOf("{");
  const end = trimmed.lastIndexOf("}");
  if (start >= 0 && end > start) return trimmed.slice(start, end + 1);
  return "";
}

export function extractApiError(rawJson, fallback) {
  const msg = rawJson?.error?.message;
  return typeof msg === "string" && msg.length > 0 ? msg : fallback;
}

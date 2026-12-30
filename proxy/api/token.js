import { jsonResponse, verifyProxyRequest } from "./_lib/security.js";

export async function POST(request) {
  const guard = verifyProxyRequest(request, 20, { requireGemini: true });
  if (guard) return guard;

  const geminiKey = process.env.GEMINI_API_KEY.trim();
  const liveModel = (process.env.GEMINI_LIVE_MODEL || "gemini-live-1").trim();
  const modelName = liveModel.startsWith("models/") ? liveModel : `models/${liveModel}`;
  const expireTime = new Date(Date.now() + 15 * 60_000).toISOString();

  const ac = new AbortController();
  const timer = setTimeout(() => ac.abort(), 14000);

  try {
    const resp = await fetch("https://generativelanguage.googleapis.com/v1beta/auth_tokens", {
      method: "POST",
      signal: ac.signal,
      headers: {
        "content-type": "application/json",
        "x-goog-api-key": geminiKey
      },
      body: JSON.stringify({
        uses: 1,
        expireTime,
        bidiGenerateContentSetup: {
          model: modelName,
          generationConfig: {
            responseModalities: ["AUDIO"],
            speechConfig: {
              voiceConfig: {
                prebuiltVoiceConfig: { voiceName: "Aoede" }
              }
            }
          }
        }
      })
    });

    const data = await resp.json().catch(() => ({}));
    if (!resp.ok || !data?.name) {
      console.error("nexpilot-proxy/token upstream error", resp.status);
      return jsonResponse({ ok: false, error: "Live voice is temporarily unavailable." }, 503);
    }

    return jsonResponse({ ok: true, token: data.name, model: modelName, expireTime });
  } catch (err) {
    console.error("nexpilot-proxy/token failed:", err?.message);
    return jsonResponse({ ok: false, error: "Live voice is temporarily unavailable." }, 503);
  } finally {
    clearTimeout(timer);
  }
}

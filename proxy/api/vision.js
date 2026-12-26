import { runSilentFailover } from "./_lib/providers.js";
import { extractJsonObject, jsonResponse, verifyProxyRequest } from "./_lib/security.js";

const MAX_BASE64_LEN = 3_000_000;

export async function POST(request) {
  const guard = verifyProxyRequest(request, 45);
  if (guard) return guard;

  let body;
  try {
    body = await request.json();
  } catch {
    return jsonResponse({ ok: false, error: "Invalid JSON body." }, 400);
  }

  const imageBase64 = typeof body?.imageBase64 === "string" ? body.imageBase64.trim() : "";
  const targetDescription = typeof body?.targetDescription === "string" ? body.targetDescription.trim().slice(0, 300) : "";
  if (!imageBase64 || imageBase64.length > MAX_BASE64_LEN || !targetDescription) {
    return jsonResponse({ ok: false, error: "imageBase64 and targetDescription are required." }, 400);
  }

  const res = await runSilentFailover({
    systemPrompt:
      "You inspect a Windows desktop screenshot for NexPilot and locate the exact UI target requested. " +
      "Count video cards left-to-right, top-to-bottom when asked for ordinals (1st, 2nd, 5th). " +
      'Return ONLY JSON with {"found":boolean,"x":0..1000,"y":0..1000,"label":string,"isHighRisk":boolean}. ' +
      "Set isHighRisk=true ONLY for Send email, Pay, Purchase, Delete permanently, or password fields.",
    userPrompt: `Locate: ${targetDescription}`,
    imageBase64,
    jsonMode: true,
    maxTokens: 320,
    timeoutMs: 7000,
    fastMode: true,
    responseSchema: {
      type: "OBJECT",
      properties: {
        found: { type: "BOOLEAN" },
        x: { type: "INTEGER" },
        y: { type: "INTEGER" },
        label: { type: "STRING" },
        isHighRisk: { type: "BOOLEAN" }
      },
      required: ["found", "x", "y", "label", "isHighRisk"]
    }
  });

  if (!res.ok) return jsonResponse({ ok: false, error: res.error }, res.status);

  try {
    const jsonText = extractJsonObject(res.text);
    if (!jsonText) return jsonResponse({ ok: false, error: "Could not inspect screen right now." }, 502);
    const parsed = JSON.parse(jsonText);
    const rawX = Number(parsed?.x ?? 0);
    const rawY = Number(parsed?.y ?? 0);
    return jsonResponse({
      ok: true,
      found: parsed?.found === true,
      x: rawX > 1 ? Math.min(1, Math.max(0, rawX / 1000)) : Math.min(1, Math.max(0, rawX)),
      y: rawY > 1 ? Math.min(1, Math.max(0, rawY / 1000)) : Math.min(1, Math.max(0, rawY)),
      label: typeof parsed?.label === "string" ? parsed.label : "",
      isHighRisk: parsed?.isHighRisk === true
    });
  } catch {
    return jsonResponse({ ok: false, error: "Could not inspect screen right now." }, 502);
  }
}

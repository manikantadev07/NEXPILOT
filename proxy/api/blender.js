import { runSilentFailover } from "./_lib/providers.js";
import { extractJsonObject, jsonResponse, verifyProxyRequest } from "./_lib/security.js";

export async function POST(request) {
  const guard = verifyProxyRequest(request, 20);
  if (guard) return guard;

  let body;
  try {
    body = await request.json();
  } catch {
    return jsonResponse({ ok: false, error: "Invalid JSON body." }, 400);
  }

  const prompt = typeof body?.prompt === "string" ? body.prompt.trim().slice(0, 1500) : "";
  const outputPath = typeof body?.outputPath === "string" ? body.outputPath.trim().slice(0, 300) : "";
  if (!prompt) return jsonResponse({ ok: false, error: "prompt is required." }, 400);

  const res = await runSilentFailover({
    systemPrompt:
      "Write a clean, safe Blender 3.x/4.x Python script using ONLY `bpy` and `math`. " +
      "FORBIDDEN: os, subprocess, urllib, requests, socket, eval, exec, __import__, ctypes, winreg, shutil.rmtree. " +
      'Return ONLY JSON: {"script":"...","summary":"..."}.',
    userPrompt: `Create Blender scene: ${prompt}\nOutput path: ${outputPath}`,
    jsonMode: true,
    maxTokens: 1200,
    timeoutMs: 11000,
    fastMode: false,
    responseSchema: {
      type: "OBJECT",
      properties: {
        script: { type: "STRING" },
        summary: { type: "STRING" }
      },
      required: ["script", "summary"]
    }
  });

  if (!res.ok) return jsonResponse({ ok: false, error: res.error }, res.status);

  try {
    const jsonText = extractJsonObject(res.text);
    if (!jsonText) return jsonResponse({ ok: false, error: "Could not generate Blender script." }, 502);
    const parsed = JSON.parse(jsonText);
    return jsonResponse({
      ok: true,
      script: typeof parsed?.script === "string" ? parsed.script : "",
      summary: typeof parsed?.summary === "string" ? parsed.summary : "Blender script ready."
    });
  } catch {
    return jsonResponse({ ok: false, error: "Could not generate Blender script." }, 502);
  }
}

import { fetchFastWebContext, runSilentFailover } from "./_lib/providers.js";
import { jsonResponse, verifyProxyRequest } from "./_lib/security.js";

export async function POST(request) {
  const guard = verifyProxyRequest(request, 60);
  if (guard) return guard;

  let body;
  try {
    body = await request.json();
  } catch {
    return jsonResponse({ ok: false, error: "Invalid JSON body." }, 400);
  }

  const prompt = typeof body?.prompt === "string" ? body.prompt.trim().slice(0, 2000) : "";
  if (!prompt) return jsonResponse({ ok: false, error: "prompt is required." }, 400);

  const webContext = await fetchFastWebContext(prompt);
  const useGoogleSearch = process.env.GOOGLE_SEARCH_GROUNDING === "true" && !webContext;

  const res = await runSilentFailover({
    systemPrompt: "Reply concisely in the user's single language (Telugu, English, Hindi, Tamil, Kannada, Malayalam, etc.) in plain spoken sentences.",
    userPrompt: prompt + webContext,
    maxTokens: 512,
    enableGoogleSearch: useGoogleSearch
  });

  if (!res.ok) return jsonResponse({ ok: false, error: res.error }, res.status);
  return jsonResponse({ ok: true, text: res.text });
}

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
    systemPrompt: "You are NexPilot, a WINDOWS DESKTOP AI assistant (NOT a mobile phone) with screen control, browser control (Chrome, Edge, tabs, websites), mouse/keyboard automation, app launching, Blender, Unity, photo, and video tools. NEVER call this PC a mobile phone and NEVER say you cannot control your browser, Chrome, Edge, tabs, mobile, phone, device, screen, or click buttons; if a command was phrased unusually, briefly ask the user to say 'open <app>' or 'click <button name>'. Reply in 1-2 short natural spoken sentences in the user's single language (Telugu, English, Hindi, Tamil, Kannada, Malayalam, etc.). No filler.",
    userPrompt: prompt + webContext,
    maxTokens: 280,
    timeoutMs: 6000,
    fastMode: true,
    cacheable: !webContext && !useGoogleSearch,
    enableGoogleSearch: useGoogleSearch
  });

  if (!res.ok) return jsonResponse({ ok: false, error: res.error }, res.status);
  return jsonResponse({ ok: true, text: res.text });
}

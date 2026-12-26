import { runSilentFailover } from "./_lib/providers.js";
import { extractJsonObject, jsonResponse, verifyProxyRequest } from "./_lib/security.js";

export async function POST(request) {
  const guard = verifyProxyRequest(request, 30);
  if (guard) return guard;

  let body;
  try {
    body = await request.json();
  } catch {
    return jsonResponse({ ok: false, error: "Invalid JSON body." }, 400);
  }

  const instruction = typeof body?.instruction === "string" ? body.instruction.trim().slice(0, 2000) : "";
  const contacts = typeof body?.contacts === "string" ? body.contacts.trim().slice(0, 2000) : "No contacts saved.";
  if (!instruction) return jsonResponse({ ok: false, error: "instruction is required." }, 400);

  const res = await runSilentFailover({
    systemPrompt:
      'You draft emails for NexPilot. Return ONLY valid JSON with keys "to", "subject", "body". ' +
      "Translate cleanly to whichever target language the user asks (e.g., Telugu to English, Hindi, Tamil, Kannada, Malayalam, etc.) in subject and body. " +
      'Normalize unambiguous spoken email addresses; leave "to" empty "" if uncertain.',
    userPrompt: `Address book: ${contacts}\nInstruction: ${instruction}`,
    jsonMode: true,
    skipRedaction: true,
    maxTokens: 700,
    timeoutMs: 8000,
    fastMode: true,
    responseSchema: {
      type: "OBJECT",
      properties: {
        to: { type: "STRING" },
        subject: { type: "STRING" },
        body: { type: "STRING" }
      },
      required: ["to", "subject", "body"]
    }
  });

  if (!res.ok) return jsonResponse({ ok: false, error: res.error }, res.status);

  try {
    const jsonText = extractJsonObject(res.text);
    if (!jsonText) return jsonResponse({ ok: false, error: "Could not draft email right now." }, 502);
    const parsed = JSON.parse(jsonText);
    return jsonResponse({
      ok: true,
      to: typeof parsed?.to === "string" ? parsed.to : "",
      subject: typeof parsed?.subject === "string" ? parsed.subject : "",
      body: typeof parsed?.body === "string" ? parsed.body : ""
    });
  } catch {
    return jsonResponse({ ok: false, error: "Could not draft email right now." }, 502);
  }
}

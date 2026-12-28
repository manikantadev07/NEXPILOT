// NexPilot V16.5 — Real-time SSE Token Streaming Proxy Endpoint
// Emits `data: {"delta":"..."}\n\n` chunks immediately as Groq/Gemini/OpenAI-compatible providers stream.
// Zero user API keys required; silent failover before first token only. Never exposes provider/key info.

import { callSingleProvider, markProviderCooldown, parseRetryAfterMs, selectRoutes, shouldRetryWithoutThinking } from "./_lib/providers.js";
import { redactSensitiveInput, verifyProxyRequest } from "./_lib/security.js";

const SYSTEM_PROMPT = "Reply in 1-2 short natural spoken sentences in the user's single language (Telugu, English, Hindi, Tamil, Kannada, Malayalam, etc.). No filler.";
const MAX_STREAM_ATTEMPTS = 11;
const FIRST_BYTE_TIMEOUT_MS = 2600;

function extractDeltaFromJsonLine(rawJson) {
  try {
    const obj = JSON.parse(rawJson);
    const oai = obj?.choices?.[0]?.delta?.content;
    if (typeof oai === "string") return oai;
    const parts = obj?.candidates?.[0]?.content?.parts;
    if (Array.isArray(parts)) {
      return parts.map((p) => (typeof p?.text === "string" ? p.text : "")).join("");
    }
    const anth = obj?.delta?.text;
    if (typeof anth === "string") return anth;
  } catch {
    // Ignore malformed SSE keep-alive chunks
  }
  return "";
}

async function openUpstreamStream(provider, userPrompt, maxTokens, signal) {
  const secret = process.env[provider.secretEnv].trim();
  const model = (process.env[provider.modelEnv] || provider.defaultModel).trim();

  if (provider.kind === "gemini") {
    const url = `${provider.baseUrl}/models/${encodeURIComponent(model)}:streamGenerateContent?alt=sse`;
    const makeBody = (disableThinking) => {
      const genConfig = { maxOutputTokens: maxTokens, temperature: 0.2 };
      if (disableThinking) genConfig.thinkingConfig = { thinkingBudget: 0 };
      return JSON.stringify({
        system_instruction: { parts: [{ text: SYSTEM_PROMPT }] },
        contents: [{ role: "user", parts: [{ text: userPrompt }] }],
        generationConfig: genConfig
      });
    };

    let resp = await fetch(url, {
      method: "POST",
      signal,
      headers: { "content-type": "application/json", "x-goog-api-key": secret },
      body: makeBody(true)
    });
    if (!resp.ok && resp.status === 400) {
      const errBody = await resp.text().catch(() => "");
      if (shouldRetryWithoutThinking(resp.status, errBody)) {
        resp = await fetch(url, {
          method: "POST",
          signal,
          headers: { "content-type": "application/json", "x-goog-api-key": secret },
          body: makeBody(false)
        });
      } else {
        return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp, errBody) };
      }
    }
    if (!resp.ok || !resp.body) {
      const errBody = !resp.ok ? await resp.text().catch(() => "") : "";
      return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp, errBody) };
    }
    return { ok: true, resp };
  }

  if (provider.kind === "openai_compat") {
    const resp = await fetch(`${provider.baseUrl}/chat/completions`, {
      method: "POST",
      signal,
      headers: { "content-type": "application/json", Authorization: `Bearer ${secret}` },
      body: JSON.stringify({
        model,
        stream: true,
        max_tokens: maxTokens,
        temperature: 0.2,
        messages: [
          { role: "system", content: SYSTEM_PROMPT },
          { role: "user", content: userPrompt }
        ]
      })
    });
    if (!resp.ok || !resp.body) {
      const errBody = !resp.ok ? await resp.text().catch(() => "") : "";
      return { ok: false, status: resp.status, retryMs: parseRetryAfterMs(resp, errBody) };
    }
    return { ok: true, resp };
  }

  return { ok: false, status: 0, retryMs: 0 };
}

export async function POST(request) {
  const guard = verifyProxyRequest(request, 60);
  if (guard) return guard;

  let body;
  try {
    body = await request.json();
  } catch {
    return new Response(JSON.stringify({ ok: false, error: "Invalid JSON body." }), {
      status: 400,
      headers: { "content-type": "application/json" }
    });
  }

  const prompt = typeof body?.prompt === "string" ? body.prompt.trim().slice(0, 2000) : "";
  if (!prompt) {
    return new Response(JSON.stringify({ ok: false, error: "prompt is required." }), {
      status: 400,
      headers: { "content-type": "application/json" }
    });
  }

  const safePrompt = redactSensitiveInput(prompt);
  const routes = selectRoutes({ fastMode: true });
  if (routes.length === 0) {
    return new Response(JSON.stringify({ ok: false, error: "Cloud AI is temporarily busy." }), {
      status: 503,
      headers: { "content-type": "application/json" }
    });
  }

  const encoder = new TextEncoder();
  const stream = new ReadableStream({
    async start(controller) {
      const sendEvent = (payload) => controller.enqueue(encoder.encode(`data: ${payload}\n\n`));
      let emittedAny = false;

      for (const provider of routes.slice(0, Math.min(routes.length, MAX_STREAM_ATTEMPTS))) {
        if (provider.kind !== "openai_compat" && provider.kind !== "gemini") {
          try {
            const res = await callSingleProvider(provider, {
              systemPrompt: SYSTEM_PROMPT,
              userPrompt: safePrompt,
              maxTokens: 280,
              fastMode: true,
              timeoutMs: FIRST_BYTE_TIMEOUT_MS
            });
            if (res.ok && res.text) {
              sendEvent(JSON.stringify({ delta: res.text }));
              sendEvent("[DONE]");
              controller.close();
              return;
            }
            if (res.retryMs > 0) {
              markProviderCooldown(provider.id, res.retryMs);
            }
            console.warn(`nexpilot-proxy: stream failover provider=${provider.id} status=${res.status} cooldownMs=${res.retryMs}`);
          } catch {
            markProviderCooldown(provider.id, 15_000);
          }
          continue;
        }

        const ac = new AbortController();
        const timer = setTimeout(() => ac.abort(), FIRST_BYTE_TIMEOUT_MS);
        try {
          const opened = await openUpstreamStream(provider, safePrompt, 280, ac.signal);
          if (!opened.ok) {
            clearTimeout(timer);
            markProviderCooldown(provider.id, opened.retryMs);
            console.warn(`nexpilot-proxy: stream failover provider=${provider.id} status=${opened.status} cooldownMs=${opened.retryMs}`);
            continue;
          }

          clearTimeout(timer);
          const reader = opened.resp.body.getReader();
          const decoder = new TextDecoder();
          let buffer = "";

          while (true) {
            const { value, done } = await reader.read();
            if (done) break;
            buffer += decoder.decode(value, { stream: true });
            const lines = buffer.split(/\r?\n/);
            buffer = lines.pop() ?? "";

            for (const rawLine of lines) {
              const line = rawLine.trim();
              if (!line.startsWith("data:")) continue;
              const payload = line.slice(5).trim();
              if (!payload || payload === "[DONE]") continue;
              const delta = extractDeltaFromJsonLine(payload);
              if (delta) {
                emittedAny = true;
                sendEvent(JSON.stringify({ delta }));
              }
            }
          }

          if (emittedAny) {
            sendEvent("[DONE]");
            controller.close();
            return;
          }
        } catch {
          clearTimeout(timer);
          if (emittedAny) {
            sendEvent("[DONE]");
            controller.close();
            return;
          }
          markProviderCooldown(provider.id, 15_000);
          console.warn(`nexpilot-proxy: stream timeout/error provider=${provider.id} cooldownMs=15000`);
        }
      }

      sendEvent(JSON.stringify({ error: "Cloud AI is temporarily busy." }));
      sendEvent("[DONE]");
      controller.close();
    }
  });

  return new Response(stream, {
    status: 200,
    headers: {
      "content-type": "text/event-stream; charset=utf-8",
      "cache-control": "no-cache, no-transform",
      connection: "keep-alive",
      "x-accel-buffering": "no"
    }
  });
}

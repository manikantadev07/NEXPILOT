// NexPilot v18.3 — Real-time Hedged SSE Token Streaming Proxy Endpoint
// Checks in-isolate micro-cache first (<5ms), hedges top-2 free providers in parallel (cancelling loser
// immediately once winner returns headers), and emits `data: {"delta":"..."}\n\n` chunks in real time.
// Zero user API keys required; never exposes provider/key info or logs secrets.

import { callSingleProvider, getCachedText, markProviderCooldown, parseRetryAfterMs, selectRoutes, setCachedText, shouldRetryWithoutThinking } from "./_lib/providers.js";
import { redactSensitiveInput, verifyProxyRequest } from "./_lib/security.js";

const SYSTEM_PROMPT = "You are NexPilot, a WINDOWS DESKTOP AI assistant (NOT a mobile phone) with screen control, browser control (Chrome, Edge, tabs, websites), mouse/keyboard automation, app launching, Blender, Unity, photo, and video tools. NEVER call this PC a mobile phone and NEVER say you cannot control your browser, Chrome, Edge, tabs, mobile, phone, device, screen, or click buttons; if a command was phrased unusually, briefly ask the user to say 'open <app>' or 'click <button name>'. Reply in 1-2 short natural spoken sentences in the user's single language (Telugu, English, Hindi, Tamil, Kannada, Malayalam, etc.). No filler.";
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
  const canCache = !safePrompt.includes("[REDACTED_");
  const cacheKey = canCache ? safePrompt.trim().toLowerCase() : "";
  const cachedHit = cacheKey ? getCachedText(cacheKey) : "";
  const encoder = new TextEncoder();

  if (cachedHit) {
    const cachedStream = new ReadableStream({
      start(controller) {
        controller.enqueue(encoder.encode(`data: ${JSON.stringify({ delta: cachedHit })}\n\n`));
        controller.enqueue(encoder.encode("data: [DONE]\n\n"));
        controller.close();
      }
    });
    return new Response(cachedStream, {
      status: 200,
      headers: {
        "content-type": "text/event-stream; charset=utf-8",
        "cache-control": "no-cache, no-transform",
        connection: "keep-alive",
        "x-accel-buffering": "no",
        "x-nexpilot-cache": "HIT"
      }
    });
  }

  const routes = selectRoutes({ fastMode: true });
  if (routes.length === 0) {
    return new Response(JSON.stringify({ ok: false, error: "Cloud AI is temporarily busy." }), {
      status: 503,
      headers: { "content-type": "application/json" }
    });
  }

  async function pumpUpstreamStream(openedResp, sendEvent, fullBuf) {
    const reader = openedResp.body.getReader();
    const decoder = new TextDecoder();
    let buffer = "";
    let emitted = false;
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
          emitted = true;
          fullBuf.push(delta);
          sendEvent(JSON.stringify({ delta }));
        }
      }
    }
    return emitted;
  }

  const stream = new ReadableStream({
    async start(controller) {
      const sendEvent = (payload) => controller.enqueue(encoder.encode(`data: ${payload}\n\n`));
      let emittedAny = false;
      const fullBuf = [];
      const candidates = routes.slice(0, Math.min(routes.length, MAX_STREAM_ATTEMPTS));
      const streamableHead = candidates.slice(0, 2).filter((p) => p.kind === "openai_compat" || p.kind === "gemini");

      // Hedged parallel header race across top-2 streaming providers (eliminates 2.6s sequential stall!)
      let startIndex = 0;
      if (streamableHead.length >= 2) {
        startIndex = 2;
        const controllers = streamableHead.map(() => new AbortController());
        const timers = controllers.map((ac) => setTimeout(() => ac.abort(), FIRST_BYTE_TIMEOUT_MS));
        let winnerIdx = -1;
        try {
          const winner = await Promise.any(
            streamableHead.map(async (provider, idx) => {
              try {
                const opened = await openUpstreamStream(provider, safePrompt, 280, controllers[idx].signal);
                clearTimeout(timers[idx]);
                if (!opened.ok) {
                  markProviderCooldown(provider.id, opened.retryMs);
                  console.warn(`nexpilot-proxy: stream hedge-miss provider=${provider.id} status=${opened.status} cooldownMs=${opened.retryMs}`);
                  throw new Error(`miss:${provider.id}`);
                }
                return { idx, provider, resp: opened.resp };
              } catch (err) {
                clearTimeout(timers[idx]);
                if (!controllers[idx].signal.aborted) markProviderCooldown(provider.id, 15_000);
                throw err;
              }
            })
          );
          winnerIdx = winner.idx;
          controllers.forEach((ac, i) => { if (i !== winnerIdx) { clearTimeout(timers[i]); ac.abort(); } });
          emittedAny = await pumpUpstreamStream(winner.resp, sendEvent, fullBuf);
          if (emittedAny) {
            if (cacheKey) setCachedText(cacheKey, fullBuf.join(""));
            sendEvent("[DONE]");
            controller.close();
            return;
          }
        } catch {
          controllers.forEach((ac, i) => { clearTimeout(timers[i]); ac.abort(); });
          if (emittedAny) {
            sendEvent("[DONE]");
            controller.close();
            return;
          }
        }
      }

      for (const provider of candidates.slice(startIndex)) {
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
              if (cacheKey) setCachedText(cacheKey, res.text);
              sendEvent(JSON.stringify({ delta: res.text }));
              sendEvent("[DONE]");
              controller.close();
              return;
            }
            if (res.retryMs > 0) markProviderCooldown(provider.id, res.retryMs);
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
          clearTimeout(timer);
          if (!opened.ok) {
            markProviderCooldown(provider.id, opened.retryMs);
            console.warn(`nexpilot-proxy: stream failover provider=${provider.id} status=${opened.status} cooldownMs=${opened.retryMs}`);
            continue;
          }

          emittedAny = await pumpUpstreamStream(opened.resp, sendEvent, fullBuf);
          if (emittedAny) {
            if (cacheKey) setCachedText(cacheKey, fullBuf.join(""));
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

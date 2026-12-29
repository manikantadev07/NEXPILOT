import { callSingleProvider, getConfiguredStatusMap, getProviderRegistry, isSecretSet, selectRoutes } from "./_lib/providers.js";
import { jsonResponse, verifyProxyRequest } from "./_lib/security.js";

export async function GET(request) {
  const configured = getConfiguredStatusMap();
  const configuredCount = Object.values(configured).filter(Boolean).length;
  const failoverOrder = selectRoutes({ fastMode: true }).map((p) => p.id);
  const visionOrder = selectRoutes({ needsVision: true, fastMode: true }).map((p) => p.id);
  const paidFallbackEnabled = (process.env.ALLOW_PAID_FALLBACK ?? "false").trim().toLowerCase() === "true";
  const webSearch = configured.tavily ? "tavily" : (configured.brave ? "brave" : null);

  let probe = undefined;
  try {
    const reqUrl = request?.url ? new URL(request.url) : null;
    if (reqUrl?.searchParams.get("probe") === "1") {
      const guard = verifyProxyRequest(request, 10);
      if (guard) return guard;
      const targets = getProviderRegistry().filter((p) => isSecretSet(p) && p.freeEligible);
      probe = await Promise.all(
        targets.map(async (p) => {
          const model = (process.env[p.modelEnv] || p.defaultModel).trim();
          const res = await callSingleProvider(p, {
            systemPrompt: "Reply OK",
            userPrompt: "Say OK",
            maxTokens: 16,
            fastMode: true,
            timeoutMs: 3500
          });
          return { id: p.id, model, ok: res.ok, status: res.status, ms: res.ms };
        })
      );
    }
  } catch {
    probe = [{ error: "probe_failed" }];
  }

  return jsonResponse({
    ok: true,
    service: "nexpilot-proxy",
    version: "18.3.0",
    configuredCount,
    proxyAuthToken: Boolean(process.env.NEXPILOT_PROXY_TOKEN?.trim()),
    failoverOrder,
    visionOrder,
    paidFallbackEnabled,
    webSearch,
    configured,
    ...(probe ? { probe } : {})
  });
}

import { getConfiguredStatusMap, selectRoutes } from "./_lib/providers.js";
import { jsonResponse } from "./_lib/security.js";

export async function GET() {
  const configured = getConfiguredStatusMap();
  const configuredCount = Object.values(configured).filter(Boolean).length;
  const failoverOrder = selectRoutes({ fastMode: true }).map((p) => p.id);
  const visionOrder = selectRoutes({ needsVision: true, fastMode: true }).map((p) => p.id);
  const paidFallbackEnabled = (process.env.ALLOW_PAID_FALLBACK ?? "false").trim().toLowerCase() === "true";
  const webSearch = configured.tavily ? "tavily" : (configured.brave ? "brave" : null);
  return jsonResponse({
    ok: true,
    service: "nexpilot-proxy",
    version: "17.6.0",
    configuredCount,
    proxyAuthToken: Boolean(process.env.NEXPILOT_PROXY_TOKEN?.trim()),
    failoverOrder,
    visionOrder,
    paidFallbackEnabled,
    webSearch,
    configured
  });
}

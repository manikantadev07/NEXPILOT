import { getConfiguredStatusMap } from "./_lib/providers.js";
import { jsonResponse } from "./_lib/security.js";

export async function GET() {
  const configured = getConfiguredStatusMap();
  const configuredCount = Object.values(configured).filter(Boolean).length;
  return jsonResponse({
    ok: true,
    service: "nexpilot-proxy",
    version: "14.0.0",
    configuredCount,
    proxyAuthToken: Boolean(process.env.NEXPILOT_PROXY_TOKEN?.trim()),
    configured
  });
}

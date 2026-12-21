# NexPilot V11 — API Configuration Guide

All API keys and tokens are stored **only** in **Windows Credential Manager** (per-user desktop mode) or in **Vercel Environment Variables** (central managed proxy mode). No keys are ever hardcoded in source code, installers, or GitHub.

## 1. Per-User (BYOK) Providers in `Settings → AI Provider & API Keys`

| Provider | Env Fallback | Default Model | Text / Email | Vision | Live Voice |
|---|---|---|---|---|---|
| **Google Gemini** | `GEMINI_API_KEY` / `GOOGLE_API_KEY` | `gemini-helium` | Yes | Yes | Yes (`gemini-live-1`, voice `Aoede`) |
| **OpenAI** | `OPENAI_API_KEY` | `gpt-4o-mini` | Yes | Yes | Gemini / Proxy only |
| **Anthropic Claude** | `ANTHROPIC_API_KEY` / `CLAUDE_API_KEY` | `claude-3-5-haiku-latest` | Yes | Yes | Gemini / Proxy only |
| **OpenRouter** | `OPENROUTER_API_KEY` | `openai/gpt-4o-mini` | Yes | Yes | Gemini / Proxy only |
| **Groq** | `GROQ_API_KEY` | `llama-3.3-70b-versatile` | Yes | Gemini / Proxy only | Gemini / Proxy only |
| **DeepSeek** | `DEEPSEEK_API_KEY` | `deepseek-chat` | Yes | Gemini / Proxy only | Gemini / Proxy only |
| **Ollama (Local / Cloud)** | `OLLAMA_API_KEY` (optional) | `gemma3:4b` | Yes | Yes (multimodal models) | Gemini / Proxy only |
| **Custom OpenAI-Compatible** | `OPENAI_COMPATIBLE_API_KEY` (optional) | Editable | Yes | If model supports | Gemini / Proxy only |

> Local plain `http://` URLs are allowed **strictly** for loopback (`localhost`, `127.0.0.1`, `::1`). Remote providers must use `https://` with no embedded credentials.

## 2. Central Managed Proxy Mode (`nexpilot-proxy` on Vercel)

To keep master API keys strictly server-side so end users never paste personal keys:

1. Open **Vercel Dashboard → `nexpilot-proxy` → `Settings` → `Environment Variables`**.
2. Configure for **Production**:
   - `GEMINI_API_KEY` (required)
   - `NEXPILOT_PROXY_TOKEN` (required for token-gated proxy calls)
   - `TAVILY_API_KEY` *(optional — server-side web search grounding)*
   - `BRAVE_API_KEY` *(optional — server-side web search grounding)*
   - `GOOGLE_SEARCH_GROUNDING` = `true` *(optional — Gemini Search Grounding)*
   - `SUPABASE_URL` & `SUPABASE_SERVICE_ROLE_KEY` *(optional — server-side Free/Pro daily quota enforcement)*
3. In **Vercel → `Settings` → `Deployment Protection`**, disable Vercel Authentication for **Production** (or attach a custom domain) so `NexPilot.exe` can reach `/api/*` directly.
4. For managed desktop distributions, set `"centralManagedMode": true` in `runtime.defaults.json` before packaging.

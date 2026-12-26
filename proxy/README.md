# NexPilot Unified Vercel Proxy (`proxy/`)

Standalone multi-provider AI gateway on **Vercel Functions** (Mumbai `bom1` region, Node.js `>=22`, **zero Supabase required**). All API keys live strictly in **Vercel Environment Variables** and are **never** embedded inside `NexPilot.exe` or committed to GitHub.

## Deployment URL

- **Production API URL:** `https://nexpilot-proxy.vercel.app`
- **Vercel Dashboard Project:** `manikantadev07-3130/nexpilot-proxy`
- **Root Directory (when connected to GitHub repo `manikantadev07/NEXPILOT`):** `proxy`

## Endpoints

| Route | Purpose |
|---|---|
| `GET /api/health` | Status & boolean flags showing which secrets are set (never exposes secret values). |
| `POST /api/token` | Mints single-use 15-min Gemini Live ephemeral voice token (`Aoede`, `AUDIO`). |
| `POST /api/text` | Silent failover across configured providers + optional `1.8 s` Tavily/Brave web search. |
| `POST /api/vision` | Silent failover across vision-capable providers (`0..1000` → `0.0..1.0`). |
| `POST /api/draft` | Silent failover Telugu→English email JSON drafting (`{ to, subject, body }`). |
| `POST /api/blender` | Silent failover safe `bpy` script generation for Blender. |

## Environment Variables (Vercel → Settings → Environment Variables)

### Required
- `NEXPILOT_PROXY_TOKEN` — strong random token sent in `x-nexpilot-token` header from `NexPilot.exe` Settings.

### Provider Keys (add whichever ones you have!)
- `GEMINI_API_KEY` (required for `/api/token` Live Voice; also primary text/vision)
- `GROQ_API_KEY`
- `OPENROUTER_API_KEY`
- `HF_API_TOKEN` (Fine-grained token with **Inference Providers** permission only)
- `CLOUDFLARE_API_TOKEN` + `CLOUDFLARE_ACCOUNT_ID`
- `SAMBANOVA_API_KEY`
- `MISTRAL_API_KEY`
- `NVIDIA_API_KEY`
- `COHERE_API_KEY`
- `TAVILY_API_KEY` or `BRAVE_API_KEY` (optional fast web search grounding)
- `OPENAI_API_KEY` (paid — only used when `ALLOW_PAID_FALLBACK=true`)
- `ANTHROPIC_API_KEY` (paid — only used when `ALLOW_PAID_FALLBACK=true`)

### Optional Routing Controls
- `FREE_ONLY_MODE` — default `true` (blocks paid APIs unless `ALLOW_PAID_FALLBACK=true`).
- `ALLOW_PAID_FALLBACK` — default `false` (set `true` only if you want OpenAI/Anthropic as silent last-resort fallback).
- `GOOGLE_SEARCH_GROUNDING` — default `false` (set `true` to enable Gemini Search Grounding when Tavily/Brave aren't set).
- `GEMINI_LIVE_MODEL` (default `gemini-live-1`), `GEMINI_TEXT_MODEL` (default `gemini-helium`), `GROQ_MODEL`, `OPENROUTER_MODEL`, etc.

## Silent Failover Guarantee

Users **never** see which provider answered, never see `"tier exhausted"`, and never see `"switching providers"`. Each provider has a `9 s` timeout and respects `Retry-After` cooldowns automatically. Diagnostics go strictly to **Vercel Runtime Logs**.

## Important Vercel Setting

In **Vercel Dashboard → `nexpilot-proxy` → Settings → Deployment Protection**, make sure **Vercel Authentication / SSO** is disabled for Production API calls (otherwise `NexPilot.exe` receives a Vercel login page instead of JSON). Keep `NEXPILOT_PROXY_TOKEN` enabled!

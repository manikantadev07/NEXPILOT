# NexPilot V14 — Speed Optimization, Skydive-Style 3D Automation & Silent Multi-Provider AI Gateway Guide

## 1. Why V12/V13 Felt Slower Than V7 — and Exact V14 Fixes

| Bottleneck in V12 / V13 | Root Cause | V14 Fix |
|---|---|---|
| Opening apps took ~3.6 s cold | `AppDiscovery.GetInstalledApps()` ran PowerShell `Get-StartApps` synchronously | Two-tier `AppDiscovery`: **`GetInstalledAppsFast()`** (zero PowerShell, Built-in + Registry + Start Menu + direct Blender/Unity + cached `app_index.json`), UWP refreshes in background only |
| Local commands stalled on UIA COM | `ActionDispatcher` called `GetContextSnapshot()` (`IsPasswordElementFocused()`) even for `OpenApp`, `OpenSite`, `Volume`, `Brightness`, `Battery` | Skipped `GetContextSnapshot()` for non-input actions while preserving full password/banking protection on input actions |
| Repeated Win32/DPAPI reads | `CredentialStore.Read()` hit `CredReadW` / DPAPI disk on every call | Added 2-min positive / 30-s negative in-memory cache with automatic invalidation on write/delete |
| Double session lookup on Live Voice | `ToggleVoiceAsync()` called `GetCentralSessionAsync()` twice | Reuses the already-fetched session token |
| Cloud/cache stalls blocked fallback | `LookupKnowledgeAsync` had 15 s timeout and `CentralBrainClient` had 35 s timeout with no circuit breaker | Strict `1.2 s` cache cap, `18 s` AI cap (`10 s` voice token), `20 s` cooldown circuit breaker, and instant Google browser fallback |
| Voice TTS cold start after Stop | `OfflineSpeechService.Stop()` killed the PowerShell speech worker (~1.5 s restart) | Sends `__STOP__` (`SpeakAsyncCancelAll()`) keeping worker warm + `WarmUpAsync()` on launch + `WaveOutEvent.DesiredLatency = 60` |
| Edge Function DB overhead | `ai-brain` fetched config/catalog on every call, waited for DB usage inserts before replying, and always called Tavily | 30 s warm isolate cache, `EdgeRuntime.waitUntil(...)` background metric logging, 9 s per-provider `AbortController` timeout, Tavily called only for current/web queries with 1.8 s timeout |

---

## 2. Silent Seamless Failover (Zero Provider/Tier Messages to End Users)

- Run **SQL migrations** in Supabase SQL Editor in order:
  1. `supabase/schema.sql`
  2. `supabase/quota_schema.sql`
  3. `supabase/v11_auth_history.sql`
  4. `supabase/v12_central_platform.sql`
  5. `supabase/v13_unified_gateway.sql`
  6. `supabase/v14_silent_gateway.sql`
- End users **never** see which provider answered, never see `"tier limit reached"`, and never see `"switching providers"`. All provider health, latency, tokens, and rate-limit events are logged strictly for the **Admin Dashboard** (`ai_providers` + `api_usage_logs`).
- When all cloud providers are unavailable or exhausted, NexPilot stays fast by opening Google search in the browser (for questions) and running all local computer/Blender/Unity controls offline with audio replies.

---

## 3. Exact Supabase Edge Function Secret Names

Go to **Supabase Dashboard → Edge Functions → Secrets** (or `npx supabase secrets set NAME=VALUE`) and paste only the keys you have:

| Provider | Exact Secret Name(s) | Free Tier? | Notes |
|---|---|---|---|
| **Google Gemini** | `GEMINI_API_KEY` | Yes (dynamic RPM/TPM/RPD in AI Studio) | Primary text, vision, JSON tools, and Live Voice |
| **Groq** | `GROQ_API_KEY` | Yes (org-wide RPM/RPD/TPM limits) | Ultra-fast Llama reasoning fallback |
| **OpenRouter** | `OPENROUTER_API_KEY` | Yes (50 RPD free; 1,000 RPD after $10 lifetime top-up, `:free` models) | Broad free model pool |
| **Hugging Face Router** | `HF_API_TOKEN` | Yes (limited monthly free inference credits) | Create a **Fine-grained token** with **Inference Providers** permission only (NOT full write access!) |
| **Cloudflare Workers AI** | `CLOUDFLARE_API_TOKEN` + `CLOUDFLARE_ACCOUNT_ID` | Yes (10,000 Neurons/day free, resets 00:00 UTC) | Requires both secrets |
| **Mistral AI** | `MISTRAL_API_KEY` | Experiment tier (rate limited) | OpenAI-compatible |
| **NVIDIA NIM** | `NVIDIA_API_KEY` | Trial credits | OpenAI-compatible |
| **SambaNova** | `SAMBANOVA_API_KEY` | Free dev tier where eligible | Ultra-fast |
| **Cohere** | `COHERE_API_KEY` | Non-commercial trial key | Native Cohere v2 |
| **Tavily Web Search** | `TAVILY_API_KEY` | Yes (limited free monthly searches) | Grounded current web answers (`1.8 s` timeout) |
| **OpenAI (ChatGPT API)** | `OPENAI_API_KEY` | **No ongoing free tier (Paid)** | Blocked while `FREE_ONLY_MODE` is ON unless admin turns ON `Allow Paid Fallback` and enables `openai` |
| **Anthropic Claude** | `ANTHROPIC_API_KEY` | **No ongoing free tier (Paid)** | Blocked while `FREE_ONLY_MODE` is ON unless admin turns ON `Allow Paid Fallback` and enables `anthropic` |

> **Honest Reality Check:** No provider offers truly *unlimited* free APIs for multi-user redistribution. Combining 4–6 free tiers gives much better uptime via automatic rotation, while respecting each provider's `Retry-After` headers and Terms of Service.

---

## 4. Skydive-Style Blender & Unity Automation (V14)

- **Blender (`create_blender_scene`):** Works **even offline with zero API key** via safe parametric `bpy` templates (`car`, `house`, `humanoid`/`robot`, `city`, `tree`, `rocket`, `game_level`, `room`, `showcase`). Saves `.py`, `.blend`, and Unity-ready `.glb` under `Documents\NexPilot\BlenderProjects\`. When signed in, tries cloud AI for custom scripts (8 s timeout) validated strictly by `SafetyGuard`.
- **Unity (`create_unity_project`):** Creates a complete openable Unity project under `Documents\NexPilot\UnityProjects\` with `PlayerController.cs`, `CameraFollow.cs`, `Collectible.cs`, `GameManager.cs`, auto-scene builder `Assets/Editor/NexPilotSceneBuilder.cs`, and auto-imported `.glb`/`.fbx` models from `Downloads` or `BlenderProjects`.
- **Free 3D Models (`search_3d_assets` / `import_3d_asset`):** Opens downloadable CC0 Sketchfab & Google searches in browser; after download, `"import latest model into blender"` or `"import latest model into unity"` loads it automatically.
- **Honest Limitations:** Parametric templates build clean starter/blockout 3D scenes & playable starter Unity games — **not** photorealistic AAA character sculpts or 2–10 minute AI-rendered movies offline without a dedicated cloud video/3D generation API.

---

## 5. Deploy Edge Functions

```powershell
npx supabase login
npx supabase link --project-ref <YOUR-PROJECT-REF>
npx supabase functions deploy ai-brain
npx supabase functions deploy admin-api
```

Note: `NexPilot.exe` and `NexPilot-Setup.exe` remain **unsigned (`NotSigned`)** personal builds. SmartScreen shows **More info → Run anyway**.

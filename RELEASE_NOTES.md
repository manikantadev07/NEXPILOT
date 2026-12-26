# NexPilot v14.0.0 — Release Notes

**Release Date:** 2026-12-26  
**Publisher:** Nex AI Studio  
**Platform:** Windows 10 / 11 (64-bit, `win-x64`)  
**Installer Type:** Complete self-contained single-file Windows installer (no .NET 10 installation required)

---

## Download

- **Installer:** [NexPilot-Setup.exe](https://github.com/manikantadev07/NEXPILOT/releases/latest/download/NexPilot-Setup.exe)
- **File Size:** `128,005,176` bytes (`122.08 MiB`, compressed self-contained single-file)
- **Code Signature:** `NotSigned` (unsigned personal release — SmartScreen shows `More info` → `Run anyway`)
- **SHA-256 Checksum (`NexPilot-Setup.exe`):**
  ```
  65AA99D08E9FD4AF2F5C104417C84CC0360847B4AAB0DDAB926372263ABBD994
  ```
- **Standalone App (`NexPilot.exe`):** `76,151,633` bytes | SHA-256: `1911FBD370D10229C90B396388E183B1172208B84AB566569673FA2D4EEFD4CD` | `NotSigned`
- **Real-Desktop Diagnostic (`NexPilot-DesktopTest.exe`):** `75,528,438` bytes | SHA-256: `6FA55C5F4EDF9E2C569588992B70F627D3F82B45C339CEDF40435E108D00427D` | `NotSigned`

## What's New in V14
- **1–3 s Fast Local Pipeline:** Two-tier `AppDiscovery` (zero PowerShell Tier-1: `681 ms` cold vs `4,410 ms` full UWP scan, `<5 ms` cached), skipped UIA COM snapshots for non-input actions (`OpenApp`, `OpenSite`, `Volume`, `Brightness`, `Battery`), in-memory `CredentialStore` TTL cache, single reused session lookup on Live Voice, warm `OfflineSpeechService` (`__STOP__` cancel without killing PowerShell), `WaveOutEvent.DesiredLatency = 60`, `1.2 s` Q&A cache cap + `20 s` circuit breaker, and instant Google browser fallback.
- **Silent Seamless Multi-Provider Failover:** Supabase `ai-brain` Edge Function silently rotates across configured providers with 9 s per-provider `AbortController` timeouts, 30 s warm isolate caches, `EdgeRuntime.waitUntil` background logging, and 1.8 s gated Tavily web search — **never** exposing provider names, model IDs, or tier-exhaustion messages to end users.
- **Skydive-Style Blender & Unity Automation:** Works offline with zero API keys via safe parametric `bpy` templates (`car`, `house`, `humanoid`, `city`, `tree`, `rocket`, `game_level`, `room`, `showcase`) saving `.py`, `.blend`, and Unity-ready `.glb` files; real Unity project scaffold (`PlayerController`, `CameraFollow`, `Collectible`, `GameManager`, auto scene builder, auto-imported `.glb`/`.fbx`); and CC0 3D asset search + import commands.

---

## Previous Releases (v1.0.0 – v13.0.0)

Verify your download in PowerShell before running:

```powershell
Get-FileHash "$env:USERPROFILE\Downloads\NexPilot-Setup.exe" -Algorithm SHA256
```

---

## Highlights & Features in v1.0.0

- **Orb-Only Voice-First UI:** Launches as a clean floating `72×72` cloudy white-to-azure Orb with live microphone-driven breathing/pulsing animation and concentric cyan rings. Text bars remain hidden until you explicitly choose **Right-click Orb → `Type command`**.
- **Voice-Only Responses:** Speaks answers, confirmations, and errors aloud via Gemini Live 24 kHz audio (with a thread-safe playback fix) and an offline queued Windows `System.Speech` TTS fallback for local commands and errors.
- **Always Listening Mode:** Automatically returns to active listening after finishing commands and performs bounded silent reconnects on Live session refreshes — stopping only on an actual error or explicit **Stop** (`Ctrl+Alt+F12`, Orb click, or saying `"Stop"` / `"ఆపు"` / `"ఆపేయ్"`).
- **YouTube Auto-Focus Search & Screen Vision:** Automatically clicks and focuses YouTube's search bar (UIA skipping Chrome's address bar and tab-search → Gemini Vision fallback → `VK_OEM_2` `/` shortcut), clears existing text, types Telugu/English visibly by grapheme cluster, and submits with Enter. Fixed Vision JSON parsing (`responseMimeType: "application/json"`, `responseSchema`, `maxOutputTokens: 1024`, skipping hidden `thought` parts, `0..1000` grounding coordinates) so playing items by name or position (`"play 1st video"`, `"play 5th video"`, `"ఐదో వీడియో ప్లే చేయి"`, `"రెండో మెయిల్"`) works reliably.
- **Safe Visible Gmail Drafting:** Normalizes spoken email addresses, resolves Address Book contacts, drafts English emails from Telugu instructions, and visibly types drafts into Gmail Compose. **Never sends automatically** — requires fresh explicit user confirmation (`Send now` / `ఇప్పుడు పంపు`).
- **Windows App Control & Safety Guardrails:** Discovers installed apps via Start Menu and Registry App Paths. Blocks password fields and credential/banking apps, refuses high-risk clicks without confirmation, enforces HTTPS-only URLs, and strictly allowlists key presses.
- **Security:** Zero hardcoded API keys, `.env` files, or credentials are bundled. Optional Gemini API keys are stored locally in **Windows Credential Manager**.

---

## Installation Notes & Windows SmartScreen

1. Download **`NexPilot-Setup.exe`** and verify the SHA-256 checksum above.
2. Double-click **`NexPilot-Setup.exe`**.
3. **SmartScreen Warning:** Because this build is currently **unsigned (`NotSigned`)**, Windows Defender SmartScreen may display *"Windows protected your PC"*. After confirming the SHA-256 checksum matches, click **`More info` → `Run anyway`**.
4. NexPilot installs per-user into `%LOCALAPPDATA%\Programs\NexPilot\`, creates **Desktop** and **Start Menu** shortcuts, and registers an entry in **Settings → Apps → Installed apps** for clean uninstall (`Uninstall-NexPilot.exe --uninstall`).
5. First-time setup: Right-click the **NexPilot Orb** (or system tray icon) → **`Settings`** → expand **`Setup, Microphone, Gemini API & Gmail`** to choose your mic, preferred browser (`Chrome`/`Edge`), and enter your own optional Gemini API key (`Save` → `Test` → `Done`).

## Known Notes / Offline AI

- **Basic typed commands** (`Open Calculator`, `Open Chrome`, `Open YouTube`, `scroll down`, `type <text>`, `Stop`) work offline with no API key.
- **Live voice, screen vision, and AI email drafting** require your own optional Gemini API key (configured locally in Settings).
- **Ollama** is not bundled or directly wired into this C# `NexPilot-Setup.exe` release; see the **Offline Commands & Ollama** section in [README.md](README.md) if you also want to run a local Ollama model (`gemma3:4b`) with an Ollama-compatible client.
- **Faster Response & Switching:** Batched ASCII/Telugu-safe typing (`~5–10×` faster), `FindFirst` UIA fast path before `FindAll`, `EnumWindows` + `AttachThreadInput` foreground switching, background app-index warm-up, smaller `960px` JPEG vision frames, and trimmed action delays.
- **One Consistent Voice & Language:** Pinned Gemini Live to a single voice (`Aoede`) and suppressed duplicate offline TTS while Live is connected (and pinned offline `System.Speech` to a single voice when offline) — no more mixed male/female or dual-language replies.
- **Real Windows System Volume Control:** Instant background control via `NAudio` CoreAudio (`volume up`, `volume down`, `mute`, `unmute`, `set volume 80`, `వాల్యూమ్ పెంచు`, `వాల్యూమ్ తగ్గించు`).
- **Full Mouse Arrow & Editing Keyboard Controls:** Smooth pointer movement (`move_mouse`), drag-and-drop (`drag_mouse`), left/double/right click (`click_screen_target`, `double_click_target`, `right_click_target`), and expanded safe editor shortcuts (`ctrl+b`, `ctrl+k`, `ctrl+z`, `ctrl+y`, `ctrl+shift+z`, `ctrl+s`, `f1–f12`, single letters/digits, `alt+tab`) for step-by-step control of apps like VN, Adobe Premiere Pro, CapCut, and browsers.
- **Brightness, Battery % & Media Folders:** Real laptop display brightness via Windows WMI (`brightness up`, `brightness down`, `set brightness 60`, `బ్రైట్‌నెస్ పెంచు`, `బ్రైట్నెస్ తగ్గించు`), instant battery/charge readout (`battery percentage`, `చార్జ్ ఎంత ఉంది`), and quick folder shortcuts (`Pictures`, `Videos`, `Downloads`, `Documents`).
- **Expanded Creative App Support:** Instant open aliases for **Canva** (`canva.com`), **Photopea** (`photopea.com`), **Adobe Photoshop**, **VN**, **Adobe Premiere Pro**, **CapCut**, **DaVinci Resolve**, **Blender**, and **Unity Hub** (plus smooth mouse gliding, drag-and-drop, left/double/right click, and safe editor shortcuts).
- **Optional Secure Proxy Mode (`nexpilot-proxy`):** Users can either enter their own Gemini API key (BYOK) **or** configure a **Proxy URL** + **Proxy Token** (stored in Windows Credential Manager under `NexPilot/ProxyToken`) so the master `GEMINI_API_KEY` stays safely server-side. Supports live voice via short-lived ephemeral tokens (`BidiGenerateContentConstrained`), vision, email drafting, and text Q&A.
- **Microsoft Store Alias:** Added `Open Microsoft Store` / `మైక్రోసాఫ్ట్ స్టోర్ ఓపెన్ చేయి` (`ms-windows-store:`) — free app `Get` / `Install` buttons can be clicked by user request, while paid purchases / payment / UAC prompts remain protected for manual confirmation.
- **Smooth Visible Mouse Glide, Button Clicking & Browser Tab Switching (v7):**
  - Replaced silent UIA `InvokePattern` / teleporting clicks with smooth ease-out cubic Windows mouse cursor movement (`~200ms`, real `MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK` events + `55ms` hover settle) so Chromium, YouTube, Unity, Unreal Engine, and editors receive genuine hover & click events.
  - Fixed DPI coordinate conversion in `CueWindow` (physical pixels → WPF DIPs) so the blue highlight outline & click ripple land accurately on 125%/150% Windows displays.
  - Upgraded UIA button ranking to prefer interactive controls and prevent collisions (`Like` skips `Dislike`/`Unlike`; `Subscribe` skips `Subscribed`/`Subscriptions`), and routed all `click_named_control` commands through ranked UIA → sharper `1280px` (`q=82`) Vision fallback → one-shot scroll-and-retry for YouTube below-the-fold buttons (`Like`, `Dislike`, `Subscribe`, `Share`, `Skip Ad`, `Fullscreen`).
  - Added `switch_tab` (`next`, `prev`, `1..9`, or tab name in English & Telugu) so the mouse arrow smoothly moves to Chrome/Edge tabs and clicks them (with Vision & `ctrl+tab` / `ctrl+shift+tab` / `ctrl+1..9` fallbacks).
  - Added FIFO sequential `_toolQueue` so multi-step Gemini Live tool chains execute strictly in order with zero cursor/keyboard races, plus `Unreal Engine` (`ue5`, `అన్రియల్ ఇంజిన్`) alias and expanded safe 3D/editor shortcuts (`ctrl+d`, `ctrl+g`, `ctrl+r`, `ctrl+space`, `shift+a`, `shift+d`, `alt+a`, `alt+enter`, `ctrl+shift+s`, `ctrl+shift+t`).
- **Multi-Provider & Custom AI API Support (v8):**
  - Users can now choose and save their own API key directly in **Settings → Setup, Microphone, AI APIs & Gmail** (stored strictly in **Windows Credential Manager**, never in `settings.json` or GitHub): **Google Gemini**, **OpenAI (ChatGPT)**, **Anthropic Claude**, **OpenRouter**, **Groq**, **DeepSeek**, **Ollama (Local Free / optional Cloud API key)**, and **Custom OpenAI-Compatible** (any `https://` endpoint or `http://localhost` / `http://127.0.0.1`, editable Base URL & Model name).
  - Real-time bidirectional Live Voice (`gemini-live-1`, fixed voice `Aoede`) uses **Gemini** or **Vercel Proxy**; text/email drafting works across all providers, and screen vision works on vision-capable providers (Gemini, OpenAI, Claude, OpenRouter, Ollama, Custom).
- **Gliding AI Pointer Arrow (v9):** A glowing blue click-through pointer cue (`FollowCursorAt`, `WDA_EXCLUDEFROMCAPTURE`, DPI-accurate) now visibly glides alongside the real Windows mouse cursor during every move, click, tab switch, and drag-and-drop operation, finishing with the expanding click ripple.
- **Supabase Shared Database Integration (v10):**
  - Added [`supabase/schema.sql`](supabase/schema.sql) with strict Row Level Security (RLS): `public.workflows` (public read, owner write, 5 starter workflows), `public.knowledge_cache` (opt-in non-personal Q&A cache to reduce AI API calls), and `public.user_profiles` (private per-user sync).
  - Added `SupabaseClient` + **Settings → Supabase Database** (`Supabase Project URL`, `anon` key stored in Windows Credential Manager under `NexPilot/SupabaseAnonKey`, and an opt-in checkbox **`Cache non-personal Q&A answers in Supabase`**).
  - Command routing order: local offline parser (`0 API`) → cached Supabase shared workflows (`0 API`, run through strict `ActionDispatcher` allowlists) → Supabase `knowledge_cache` lookup (`0 API` on hit) → active AI provider (with optional opt-in cache write after non-personal Q&A responses).
- **NexPilot V11 — Real-Time Computer-Use Agent Upgrades:**
  - **Window & Packaged App Control:** Added `WindowAction` (`minimize`, `maximize`, `restore`, `close` via Win32 `ShowWindow` / `WM_CLOSE`), `IsHungAppWindow` detection, and dynamic UWP/Store app discovery via bounded `-NonInteractive` `Get-StartApps` (111 apps discovered on this PC).
  - **Hybrid Screen Understanding:** Added `16×16` grayscale luminance frame hashing (`ScreenChangeDetector`), `UiAutomationHelper.GetAccessibleSummary`, and built-in **Windows.Media.Ocr** (`ReadTextWithWindowsOcrAsync` with `ConfigureAwait(false)` deadlock fix) so NexPilot reads visible text without wasting Vision API calls when the screen hasn't changed.
  - **Goal-Based Multi-Step `AgentLoopService` (`run_goal`):** Executes bounded `Observe → Plan → Execute → Verify Screen Change → Recover → Speak` loops with manual mouse-takeover auto-pause, `Ctrl+Alt+F12` instant stop, banking/payment/CAPTCHA blocking, irreversible-action non-retry safety, and `<UNTRUSTED_SCREEN_TEXT>` prompt-injection framing.
  - **Multi-User Supabase Auth & Private Task History:** Added [`supabase/v11_auth_history.sql`](supabase/v11_auth_history.sql), `SignUp`/`SignIn`/`RefreshSession`/`SignOut`/`SaveTaskHistory` in `SupabaseClient`, and **Settings → User Account** controls (sessions stored in Windows Credential Manager under `NexPilot/SupabaseSession`).
  - **Echo-Suppressed Multilingual Voice:** Updated `AudioService` with playback echo damping (preserving loud voice barge-in interruption `level >= 0.42`) and updated Gemini Live system instructions for automatic language detection (Telugu, English, Hindi, Tamil, Kannada, Malayalam, mixed-language commands).
  - **Real Desktop Diagnostics Mode:** Added `NexPilot.exe --test-desktop <out.json>` (see [docs/API_CONFIGURATION.md](docs/API_CONFIGURATION.md) and [docs/SUPABASE_SETUP.md](docs/SUPABASE_SETUP.md)).
- **NexPilot V12 — Centralized Online AI Brain (Supabase-Primary, Zero User API Keys, Zero Local LLMs):**
  - **Centralized Supabase Backend:** Added [`supabase/v12_central_platform.sql`](supabase/v12_central_platform.sql) (`admin_users`, `is_admin()`, `platform_config`, `api_usage_logs`, multi-feature `user_plans`, and atomic `check_and_consume_quota` RPC) plus Supabase Edge Functions [`ai-brain`](supabase/functions/ai-brain/index.ts) and [`admin-api`](supabase/functions/admin-api/index.ts) — all provider API keys live strictly in Supabase Edge Function Secrets!
  - **Admin Dashboard:** Added [`admin-dashboard/index.html`](admin-dashboard/index.html) (`ADMIN_DASHBOARD_JS_OK`) with backend-enforced admin auth, live stats, Emergency Global Shutdown, hot provider/model switching, Free/Pro limits, user block/unblock, and error logs.
  - **Centralized Desktop Client:** Added `CentralBrainClient`, enabled `"centralManagedMode": true` in `runtime.defaults.json`, hid user-facing API key boxes in `SettingsWindow`, added **`Check Quota`** and **`Delete Account`** controls, and routed Live Voice (via short-lived ephemeral token), Vision, Q&A, Email Drafting, Goal Planning, and Blender script generation through Supabase Edge Functions.
  - **Blender & Verified Software Install Modules:** Added `BlenderAutomation.cs` with strict `SafetyGuard.ValidateBlenderScript` (requires `import bpy`/`from bpy`, blocks `os`/`subprocess`/`urllib`/`eval`/`exec`/`ctypes`/`winreg`/`shutil.rmtree`) and `SafetyGuard.IsValidWingetPackageId` for confirmed `winget` installs.
  - **Setup Docs:** See [docs/CENTRAL_PLATFORM_SETUP.md](docs/CENTRAL_PLATFORM_SETUP.md).
- **NexPilot V13 — Unified Multi-Provider Cloud AI Gateway, Root-Cause Diagnostics & DPAPI Fallback:**
  - **Unified 11+ Provider Gateway & Intelligent Router:** Added [`supabase/v13_unified_gateway.sql`](supabase/v13_unified_gateway.sql) (`ai_providers`, `ai_models`, `user_preferences`, `task_sessions`, `conversation_messages`, `record_provider_usage` RPC) and [`supabase/functions/_shared/providers.ts`](supabase/functions/_shared/providers.ts) supporting Google Gemini, Groq, OpenRouter, Mistral AI, Cloudflare Workers AI, NVIDIA NIM, SambaNova, Cohere, Hugging Face Router, OpenAI, and Anthropic Claude — **`FREE_ONLY_MODE` ON by default**, capability-based routing, `Retry-After` cooldown respect, PII redaction, and live model discovery (`admin-api`).
  - **Upgraded Admin Dashboard:** [`admin-dashboard/index.html`](admin-dashboard/index.html) (`V13_ADMIN_DASHBOARD_JS_OK`) adds provider secret status, health badges, quotas, `FREE_ONLY_MODE` toggle, `Allow Paid Fallback` toggle, `PII Redaction` toggle, model catalog, live model discovery button, and user/global limits.
  - **DPAPI Credential Fallback & Win32 Integrity Diagnostics:** Upgraded `WindowsCredentialStore` with automatic **Windows DPAPI (`crypt32!CryptProtectData`, CurrentUser)** fallback when Credential Manager denies access (`Win32 error 5`), added `PrivacyRedactor.cs`, upgraded `Win32Interop` (`SendMouseMoveAbsoluteChecked`, `SendScrollChecked`, `GetCurrentProcessIntegrityLevel`, `GetCurrentSessionId`), and built standalone **`NexPilot-DesktopTest.exe`** (`tools/NexPilot.DesktopTest/`).
  - **Guide:** See [docs/UNIFIED_GATEWAY_GUIDE.md](docs/UNIFIED_GATEWAY_GUIDE.md).
- **Verification:** `116/116` unit tests pass (`dotnet test`, `412 ms`), `V13_ADMIN_DASHBOARD_JS_OK`, all projects (`NexPilot.Core`, `NexPilot.App`, `NexPilot.Installer`, `NexPilot.DesktopTest`) publish with **0 warnings and 0 errors** for `win-x64`. On `--test-desktop` (`Win 11 NT 10.0.26300.0`, `.NET 10.0.15`, `ProcessIntegrity: Low (RID 4096)`, `SessionId: 6`): **`8 PASSED, 0 FAILED, 2 BLOCKED, 0 NOT TESTED`** (`WindowsDPAPI.RoundTrip` PASSED in `24 ms`; `Win32.PhysicalMouseMove` and `CredentialManager.RoundTrip` accurately classified **`BLOCKED`** due to Low-integrity sandbox UIPI / `Win32 error 5`). Run `NexPilot-DesktopTest.exe` on a normal Medium-integrity desktop to verify live physical mouse/click/drag and CredMan.

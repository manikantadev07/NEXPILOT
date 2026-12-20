# NexPilot v1.0.0 — Release Notes

**Release Date:** 2026-12-20  
**Publisher:** Nex AI Studio  
**Platform:** Windows 10 / 11 (64-bit, `win-x64`)  
**Installer Type:** Complete self-contained single-file Windows installer (no .NET 10 installation required)

---

## Download

- **Installer:** [NexPilot-Setup.exe](https://github.com/manikantadev07/NexPilot/releases/latest/download/NexPilot-Setup.exe)
- **File Size:** `127,934,518` bytes (`122.01 MiB` / `127.93 MB`, compressed self-contained single-file)
- **Code Signature:** `NotSigned` (unsigned personal release)
- **SHA-256 Checksum (`NexPilot-Setup.exe`):**
  ```
  7B5E045D511F56BEF2B7E050C72EA74F6DF826421E3AA331585551DD709F5DB0
  ```

*(The embedded standalone app `NexPilot.exe` is `76,081,135` bytes, SHA-256: `C1239E460BA5D413DE179F1BC8198E1A7EF8104FEEB3EA2894C9FC293F9B257B`.)*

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
- **Verification:** `90/90` unit tests pass (`dotnet test`) and all three projects (`NexPilot.Core`, `NexPilot.App`, `NexPilot.Installer`) publish with **0 warnings and 0 errors** for `win-x64`. End-to-end live voice/vision/Supabase checks depend on each user's microphone, display driver (for WMI brightness), Chrome profile state, and chosen AI API key / Supabase project configuration.

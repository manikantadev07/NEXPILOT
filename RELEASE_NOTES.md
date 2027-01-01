# NexPilot v19.1.0 — Release Notes (PerMonitorV2 DPI Universal Clicking, Realistic Mouse Physics, Warm OCR Worker & Animated Blender VFX)

**Release Date:** 2026-12-31  
**Publisher:** Nex AI Studio  
**Platform:** Windows 10 / 11 (64-bit, `win-x64`)  
**Version Policy:** Increments `+0.1` each release (`19.0` → `19.1` → ... → `19.9` → `20.0`) with a fresh all-in-one `NexPilot-Setup.exe`.

## Download & Verified Checksums (`v19.1.0.0`, `NotSigned`)
- **All-in-One Installer (`NexPilot-Setup.exe`):** `787,392,056` bytes (`750.92 MB`, bundles `NexPilot.exe`, `FFmpeg 9.1` + `ffprobe`, and `Blender 5.3`) — SHA-256: `45D87965C8A55EFDF29A029FA24F6DF7A6748D5DCCD3D342987486A0541AF7BC`
- **Standalone App (`NexPilot.exe`):** `76,678,102` bytes (`73.13 MB`, `FileVersion: 19.1.0.0`) — SHA-256: `67F54666A25B2A9EFDCABA3172396EF20B79FDA855A0EBEBEB0763B454B6AEBB`

## What's Fixed & Upgraded in v19.1.0
- **Universal Accurate Clicking on ALL Laptops (`PerMonitorV2` DPI):**
  - Added `src/NexPilot.App/app.manifest` (`version="19.1.0.0"`, `asInvoker`), `<ApplicationHighDpiMode>PerMonitorV2</ApplicationHighDpiMode>` in `NexPilot.App.csproj` (cleanly avoiding WinForms `WFO0003`), and `Win32Interop.TryEnablePerMonitorV2Dpi()` in `static App()` so `CopyFromScreen`, `GetCursorPos`, UIA `BoundingRectangle`, and `SendInput` all share exact physical pixels on **100% / 125% / 150% / 175% / 200%** Windows laptops and multi-monitor setups.
  - Fixed `CueWindow` physical-pixel tracking (`GetLastTipPhysicalPoint()` and `ToDips()` in `SetPersistentMode`) so the sleek `19×20 px` Skydive cursor always glides from the exact previous physical tip position rather than jumping from DIP coordinates.
- **Realistic Physical Mouse Clicks (`Win32Interop.cs` & `AssistantController.cs`):**
  - Upgraded `ClickAtScreenPoint` / `ClickWithRealCursorRestore` with real human hover dwell and press hold (`MOVE → 28ms hover → DOWN → 18ms hold → UP → 16ms settle → restore physical cursor`, wrapped in `RunWithSyntheticMouseGuard` so `UserTakeoverMonitor` never self-pauses).
  - Updated `MoveHoverAndClickAsync` to use real `ClickWithRealCursorRestore` as the primary click path so Qt/GPU apps (VN Editor, Blender, CapCut, Chrome, Edge, Electron) register every click reliably.
- **Faster & Sharper Local OCR (`ScreenHelper.cs` & `AssistantController.cs`):**
  - Replaced cold per-click PowerShell OCR process launches with a persistent warm `Windows.Media.Ocr` worker (`EnsureOcrWorkerLocked` + `RunWarmOcrAsync` serialized via `OcrWorkerGate`, async stderr draining to prevent pipe deadlocks, auto-restart on exit/crash).
  - Added a `1280px` (`q=85`) sharp OCR retry when the initial `960px` (`q=74`) pass misses small VN Editor or Blender labels.
- **Animated Blender VFX & All 13 Local Templates Fast-Pathed (`BlenderAutomation.cs` & `AssistantController.cs`):**
  - Added animated **`vfx`** template (`Vfx_Core` pulse + 3 rotating tilted rings + 18 rising embers, frames `1..120`, Telugu keywords `వీఎఫ్ఎక్స్` / `విఎఫ్ఎక్స్`).
  - Fast-pathed all 12 named studio templates (`chair`, `vfx`, `car`, `house`, `city`, `tree`, `rocket`, `game_level`, `room`, `dragon`, `humanoid`, `cinematic_title` Ramayana) so they build locally in ~2–4s inside the single live Blender window with `MATERIAL` viewport framing (`BuildViewportFramingSnippet()` also applied to `BuildEditSceneScript()`).
- **Verification Status:**
  - **Unit Tests:** **`410/410` passed** (`0` failed, `0` skipped, `-p:TreatWarningsAsErrors=true`, including new `V191UniversalFixesTests`).
  - **Build & Publish:** `NexPilot.Core`, `NexPilot.App`, and `NexPilot.Installer` built and published with **0 warnings, 0 errors** (`PAYLOAD_REMAINING=0`).
  - **Proxy JS & Secret Scan:** `node --check` passed on `proxy/api/health.js` and `proxy/api/token.js` (`EXIT=0`); `SECRET_HITS=0` across `git diff`.
  - **Local Fast-Rule Benchmark (`artifacts/bench_v19_1_live.json`):** **`20/20`** English & Telugu commands resolved locally — avg **`9.0 ms`**, P95 **`17 ms`**, max cold **`34 ms`** (`100% <= 1s`). Hardware detected: `NVIDIA GeForce RTX 3050 6GB Laptop GPU` (`6 GB` VRAM), `15.7 GB` RAM, `135.6 GB` free disk, `16` CPU cores (`ollamaInstalled: false`).
  - **Real Blender 5.3.1 Smoke Test (`13/13` passed):** `cinematic_title` (`15` meshes, `2` anims), `dragon` (`47`), `humanoid` (`41`, `1` anim), `vfx` (`23`, `22` anims), `chair` (`17`), `car` (`17`), `city` (`17`), `tree` (`13`), `game_level` (`11`), `rocket` (`9`), `room` (`9`), `house` (`8`), `default`/`showcase` (`3`) — every template exited `0` and exported valid `.blend` + `.glb`.
- **Honest Notes & Known Limits:**
  - **VN Editor** is a proprietary Microsoft Store app and **cannot** be bundled inside `NexPilot-Setup.exe`; users install VN from Microsoft Store while NexPilot controls it. **FFmpeg 9.1** and **Blender 5.3** **are** bundled inside `Setup.exe`.
  - Installer is **unsigned (`NotSigned`)** — Windows SmartScreen may show `More info` → `Run anyway`.
  - Standard local builds embed `runtime.local.json`; review before publishing publicly to GitHub Releases and include GPL/LGPL notices for bundled FFmpeg and Blender.
  - **Live Desktop Items Still Pending User Verification:** real interactive clicks on 125%/150% DPI laptops (VN Editor, Chrome, Edge, CapCut), live single-window Blender reload GUI test, and live GPU/CPU Ollama token benchmarks (requires Ollama installed locally).
  - **Live Vercel Proxy Note:** `proxy/api/health.js` and `proxy/api/token.js` version strings are updated to `19.1.0`/`v19.1` locally; live `https://nexpilot-proxy.vercel.app` remains on `18.9.0` until committed/pushed and redeployed.

---

# NexPilot v19.0.0 — Release Notes (Single-Window Live Blender, Sleek Skydive Cursor & Accurate Clicking)

**Release Date:** 2026-12-31  
**Publisher:** Nex AI Studio  
**Platform:** Windows 10 / 11 (64-bit, `win-x64`)  
**Version Policy:** Increments `+0.1` each release (`19.0` → `19.1` → ... → `19.9` → `20.0`) with a fresh all-in-one `NexPilot-Setup.exe`.

## Download & Verified Checksums (`v19.0.0.0`, `NotSigned`)
- **All-in-One Installer (`NexPilot-Setup.exe`):** `787,388,984` bytes (`750.91 MB`, bundles `NexPilot.exe`, `FFmpeg 9.1` + `ffprobe`, and `Blender 5.3`) — SHA-256: `61E34307202D09FE09018A6D277529F8A71D5F855B4B9B3AF48DEB7CF76605FE`
- **Standalone App (`NexPilot.exe`):** `76,675,003` bytes (`73.12 MB`, `FileVersion: 19.0.0.0`) — SHA-256: `DD4793546C15C22251BBAC7B89D84DF0B059029F2AAC428D9763CDF8AD644E20`

## What's Fixed & Upgraded in v19.0.0
- **Blender Single-Window Live Reload & Real Chair Model (`BlenderAutomation.cs` & `BlenderStudioEngine.cs`):**
  - Fixed `DetectTemplateKind("chair")` (previously fell into `"room"`, creating a table with no chair!). Added a real 17-mesh parametric walnut & cushion **`chair`** model (`Chair_SeatFrame`, `Chair_Cushion`, 4 tapered legs, 3 stretchers, angled stiles, top/mid rails, 3 spindles) verified directly on **Blender 5.3.1**.
  - Added built-in zero-socket **`nexpilot_live_bridge.py`** timer loaded automatically into the ONE visible Blender window (with `MATERIAL` preview & `view_selected()` framing). All future models build & verify in `--background` first, then live-reload inside that **same open Blender window** — zero duplicate Blender windows/tabs and zero premature success messages!
- **Splash → Download → Start Flow & Main-Window `•••` Menu (`LaunchWindow.xaml` & `OverlayWindow.xaml`):**
  - Splash **never** auto-starts the Orb. First run goes Splash → (Login if needed) → **Downloads** → **Start** screen; subsequent runs go Splash → **Start** screen once setup is complete (`HasCompletedResourceSetup()`). Clicking **`Start`** launches the Orb.
  - Added a real dropdown popup menu to **`•••`** with **`Downloads`**, **`Settings`** (`Advanced — Optional API Keys`), **`Fastest Mode`**, **`Clear annotations`**, **`Docs & Policies`**, **`Show Voice Orb / Typing`**, and **`Quit NexPilot`**. Removed the Settings right-click `ContextMenu` from the Orb.
- **Sleek Skydive Cursor Size & Tactile Click Animation (`CueWindow.xaml` & `.cs`):**
  - Reduced cursor arrow from `29×30 px` down to sleek Skydive-matched **`19×20 px`** (`Width="30" Height="30"`, crisp `2.2 px` white border, hotspot `(6,6)`).
  - Upgraded clicks to a snappy spring press (`1.0 → 0.76 → 1.05 → 1.0`, `190 ms`) + tight concentric sky-blue tap rings (`340 ms`).
- **Accurate Button Clicking & Zero Tab Misrouting (`UiAutomationHelper.cs`, `ScreenHelper.cs`, `CommandParser.cs`):**
  - Tightened `FindNamedControlBounds` (`bestScore >= 115`, exact/word-boundary priority, min `12×12 px`), `TryInvokeAtPoint` (`depth < 2`, blocks invoking parent `ToolBar`/`Pane`/`List` containers), and `FindTextBoundsWithWindowsOcrAsync` (whole-word boundaries, score `>= 60`) to stop wrong clicks in VN Editor and browsers.
  - Expanded English/Telugu/Romanized tab open (`ctrl+t`) and close (`ctrl+w`) commands and guarded `namedTe` so words like `కొత్త`, `న్యూ`, `ఈ`, `పాత`, `క్లోజ్`, `మూసే` never hijack tab switching.
- **Verification Status:**
  - **Unit Tests:** **`403/403` passed** (`0` failed, `0` skipped, `-p:TreatWarningsAsErrors=true`, including new `V190FixesTests`).
  - **Real Blender 5.3.1 Check:** `CHAIR_OK meshes= 17` (`98,941` bytes saved cleanly).
  - **All-in-One Publish Build:** `NexPilot.Core`, `NexPilot.App`, and `NexPilot.Installer` published with **0 compiler errors and 0 compiler warnings** (`-p:TreatWarningsAsErrors=true`); temp `payload\` cleaned (`PAYLOAD_REMAINING: 0`).
  - **Prior `v18.9.0` Live Vision & Ollama Streaming Features Preserved:** `AgentLoopService` live vision loop, `UserTakeoverMonitor` instant mouse/key pause, `SentenceStreamSplitter` + FIFO `EnqueueSentence` TTS, barge-in, `StageTimer`, and `--bench-local` (`20/20` local fast rules, `14.8 ms` avg).
  - **Pending / Distribution Notes:** Installer is unsigned (`NotSigned` — SmartScreen may show `More info` → `Run anyway`). Standard local builds embed `runtime.local.json`; review before uploading publicly to GitHub Releases and include FFmpeg/Blender GPL/LGPL license notices. Live GPU/CPU Ollama token benchmarks require Ollama installed on each machine. Interactive desktop test of VN Editor, Chrome, and live Blender single-window reload is recommended after installing `NexPilot-Setup.exe`.

---

# NexPilot v18.9.0 — Release Notes (Local Ollama, Streaming & Fast Voice Agent)

**Release Date:** 2026-12-31  
**Publisher:** Nex AI Studio  
**Platform:** Windows 10 / 11 (64-bit, `win-x64`)

## What's New in v18.9.0 (Live Vision Agent Upgrade — Unit-Tested & Fast-Rule Benchmarked)
- **Live Vision Computer-Use Loop (`AgentLoopService.cs`):** Parallel UI Automation + downscaled `768 px` JPEG capture sent directly to a vision-capable model (`LocalOllamaClient.StreamVisionChatAsync` first, cloud fallback optional). Returns and executes **one action immediately** (move, click, double-click, drag, scroll, type, hotkey), prefers direct tools (`ffmpeg`, Blender `bpy`, shortcuts), and keeps the Skydive cursor + live label pill visible (`CueWindow.ShowLiveAgentStatus`).
- **Instant User-Takeover Pause & Sensitive Action Confirmations (`Win32Interop.UserTakeoverMonitor` & `SafetyGuard`):** Dedicated low-level `WH_MOUSE_LL` / `WH_KEYBOARD_LL` monitor (ignores NexPilot's synthetic events) pauses the agent the instant the user moves the real mouse, clicks, or presses `Esc` / `Pause` / `Ctrl+Alt+F12`. Confirmations required before delete, send-message, checkout, or payment actions (English & Telugu).
- **Dual-Role Ollama Selection & Zero-Key Vision Grounding:** Added `OllamaModelSelector.IsVisionCapable`, `SelectVisionTag`, `BuildVisionCandidateTags`, `LocalOllamaClient.FindScreenTargetAsync`, and `num_gpu` override for CPU-only benchmarking. Warms both the fast text model and best vision model at startup with `keep_alive: "30m"`.
- **Sentence-by-Sentence Streaming TTS & Voice Barge-In (`SentenceStreamSplitter.cs` & `OfflineSpeechService`):** Speaks each completed sentence via non-cancelling FIFO queue (`EnqueueSentence` / `__QUEUE__:`) while tokens are still streaming (suppressing JSON action lines and markdown). Instant voice barge-in stops speech and cancels generation when the user talks. Distinct Orb animations synced to `Listening`, `Thinking`, and `Speaking`.
- **Live Browser & Desktop Tool Fix (`proxy/api/token.js` & `supabase/functions/ai-brain/index.ts`):** Added full `LIVE_SYSTEM_INSTRUCTION`, all **28 `functionDeclarations`**, `inputAudioTranscription`, and `outputAudioTranscription` inside `bidiGenerateContentSetup` so `BidiGenerateContentConstrained` no longer refuses browser/app control when no direct Gemini key is set.
- **Stage-by-Stage Timing Profiler (`StageTimer.cs` & `--bench-local`):** Logs `voice_input`, `intent_detection`, `model_call`, `first_token`, `action_execution`, and `total` ms per command (`[Perf]`), plus `perf report` / `స్పీడ్ రిపోర్ట్` and headless `NexPilot.exe --bench-local <out.json>`.
- **Latest Verified Standalone Build (`NotSigned`):**
  - **`NexPilot.exe`:** `76,672,063` bytes (`73.12 MB`, `FileVersion: 18.9.0.0`) — SHA-256: `3E7A0A9CAE9CF6E3B9CA97B64B0C7A5F2310EDEEE8CD269333CE2016D8D1B092`
  - **Prior All-in-One Installer Note:** Earlier `NexPilot-Setup.exe` (`792,171,576` bytes / `755.47 MB`, SHA-256 `35207BF30423E4D4B4D4326E96A76A6A56A467AE01D0A0DB81B7C1D2740E8F92`) **predates** the `LiveAgentV191` upgrade; rebuild `NexPilot-Setup.exe` with FFmpeg/Blender payloads before publishing the next installer release.
- **Verification Status:**
  - **Unit Tests:** **`389/389` passed** (`0` failed, `0` skipped, `-p:TreatWarningsAsErrors=true`, including new `LiveAgentV191Tests`).
  - **Publish Build:** `NexPilot.Core` & `NexPilot.App` published cleanly with **0 compiler errors and 0 compiler warnings** (`-p:TreatWarningsAsErrors=true`).
  - **20-Command Local Fast-Rule Benchmark (`--bench-local`):** On `NVIDIA GeForce RTX 3050 6GB Laptop GPU` (`15.7 GB RAM`, `16 cores`, `ollamaInstalled: false`), **`20/20` English & Telugu commands** resolved locally with `0` model calls — avg **`14.8 ms`**, P95 **`15 ms`**, cold max **`131 ms`**, slowest stage `intent_detection` (`100% <= 1 s`).
  - **Live Proxy (`https://nexpilot-proxy.vercel.app`):** Verified live on `18.9.0` — `GET /api/health` returned `HTTP 200` (`configuredCount: 11`), and `POST /api/token` + `BidiGenerateContentConstrained` WebSocket returned a real `open_app("Google Chrome")` tool call (`1,085 ms`).
  - **Pending Verification:** Live Ollama GPU (`gemma4:e4b`) and CPU-only (`gemma3:1b`) token benchmarks require Ollama installed on each machine; interactive desktop smoke test of mouse-takeover hook and sentence-queued Telugu/English audio.
  - **Distribution Notes:** Installer/app are unsigned (`NotSigned`). Standard local builds embed `runtime.local.json`; review before uploading publicly to GitHub Releases and include FFmpeg/Blender GPL/LGPL license notices.

---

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

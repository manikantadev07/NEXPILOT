# NexPilot v18.4.0 — GitHub Release Notes

**Tag:** `v18.4.0`  
**Release Title:** `NexPilot v18.4.0 — Computer-Use Desktop Assistant, Natural Clicks, Compact Orb & HTTP/2 Proxy`  
**Branch:** `manikanta.dev07`  
**Build Quality:** `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` — **0 Errors, 0 Warnings**, **`337/337` Tests PASSED**

---

## What's New in v18.4.0

### 1. Natural Telugu / English / Romanized Click Fix (VN Editor & Any Desktop App)
- Fixed the bug where saying `"New Project button click cheyi"`, `"న్యూ ప్రాజెక్ట్ బటన్ క్లిక్ చెయ్"`, `"VN లో New Project క్లిక్ చెయ్"`, or `"click on New Project"` fell through to plain text chat and replied *"I cannot control your screen."*
- Added full prefix + suffix + app-hint click parsing (`click`, `tap`, `press`, `select`, `double click`, `right click`, `hover`, `క్లిక్ చెయ్`, `నొక్కు`, `ప్రెస్ చెయ్`) with automatic optional window focus (`VN లో ...`, `VN lo ...`, `in VN`).
- **Upgraded click lookup order:** **UI Automation → Local Windows.Media.Ocr bounding boxes (instant, zero API quota, hits dark Qt/canvas apps like VN, CapCut, DaVinci, Blender!) → Cloud Vision fallback** (for icon-only buttons).
- Updated cloud & client system prompts so the assistant never falsely claims it cannot control the screen.

### 2. Compact Skydive-Style Orb Bar + Click-to-Type Fix
- Fixed the `WS_EX_NOACTIVATE` overlay focus bug where clicking `"Message NexPilot..."` directly with the mouse prevented typing! Clicking anywhere on the compact bar now activates focus cleanly, and pressing `Enter` or clicking away restores non-activating mode so background apps keep focus.
- Shrunk the resting floating capsule to sleek Skydive proportions (`220×38`, `56×56` orb, `7×7` status dot + translucent halo aligned dead-center beside `"Ask NexPilot..."` and `28×28` glowing blue mic button).
- Fixed explicit pack URIs (`pack://application:,,,/NexPilot;component/Assets/nexpilot-orb.png`) in `OverlayWindow.xaml` and `LaunchWindow.xaml` so the glowing orb always renders cleanly.
- Active-control `StatusPill` with live **`Pause` / `Resume` / Emergency `Stop`** appears only during active multi-step computer-use tasks.

### 3. Modular Computer-Use Pipeline, Privacy & Safety
- Thread-safe `ComputerUseControlState` (`Pause`, `Resume`, `Cancel`, `EmergencyStop` via `Ctrl+Alt+F12`).
- Explicit `ScreenControlPermissionGranted` prompt before the first autonomous multi-step screen/input run.
- `DisplayGeometryHelper` handles multi-monitor negative offsets and 125%–250% DPI scaling.
- `AppToolProfileCatalog` adapts instructions across Blender, Unity, Video Editors, Photo Editors, Browsers, Code Editors, and generic desktop apps.
- `SafeFilePreservation` preserves originals with non-overwriting `-vN` exports and `.nexpilot_backups`.
- Enhanced `AppLogger` + `PrivacyRedactor` redact API keys, JWTs, `Bearer` / `x-nexpilot-token`, passwords/OTPs/PINs, cards, and phone numbers.
- Untrusted `<UNTRUSTED_SCREEN_TEXT>` framing + irreversible control gating (never auto-sends emails, pays, purchases, installs, or deletes permanently).
- Honest `Unverified` reporting when a multi-step action produces no observable screen change.

### 4. Faster Cloud Proxy & HTTP/2 Client (3.15× Faster!)
- Replaced per-client HTTP/1.1 with pooled HTTP/2 `SocketsHttpHandler` (`PooledConnectionLifetime = 5m`, keep-alive pings, GZip/Deflate/Brotli decompression) across `GeminiClient`, `MultiProviderAiClient`, `CentralBrainClient`, and `LocalOllamaClient`.
- **Measured live latency (`https://nexpilot-proxy.vercel.app/api/health`, `bom1`):**
  - Before (`new HttpClient()`, HTTP/1.1): **`360.0 ms`** warm avg (cold `4,919 ms`)
  - After (`CreatePooledHttpClient`, HTTP/2): **`114.3 ms`** warm avg (**peak `99 ms`**, **−68% latency / 3.15× faster**)
- Upgraded local `proxy/api/stream.js` with in-isolate micro-cache (`<5 ms` HIT) and hedged top-2 parallel SSE streaming. *(Note: live Vercel edge currently runs `17.8.0` until `proxy/` is redeployed.)*

---

## How NexPilot's Model & Hybrid AI Architecture Works

NexPilot is **NOT** a single hardcoded model — it uses a **4-layer hybrid routing architecture** so fast desktop commands never wait on cloud APIs:

1. **Layer 1 — Instant Deterministic Local Router (`<5 ms`, Zero API, Works Offline):**
   - Handles app launch (`Open VN`, `Chrome`), window actions (`Minimize`, `Split screen`), natural click/double-click/right-click (`VN లో New Project క్లిక్ చెయ్`), browser tabs, YouTube search/play/like/subscribe, volume, brightness, battery, greetings (`"హాయ్"` → instant Telugu voice!), `Stop`/`ఆపు`, and direct creative studio commands.
2. **Layer 2 — On-Screen Control (UIA + Local OCR + Vision):**
   - Checks **Windows UI Automation** first, then **built-in `Windows.Media.Ocr`** bounding-box matching (instant, works in dark Qt/Electron/canvas apps like VN Editor, zero API cost), then **Cloud Vision** only for icon-only targets. Moves the box-free **#18 Neural Feather Cursor** visibly to every click.
3. **Layer 3 — Specialized Creative Engines (Local & Non-Destructive):**
   - **Blender `5.3.1`:** Trusted `executor.py` Python plan runner (parametric modeling, materials, lighting, `.blend` save, `.glb` export + reimport check, live preview).
   - **Unity `6000.6.9f1`:** Generates C# scripts, `Main.unity` auto-builder (`NexPilotSceneBuilder.cs`), `Packages/manifest.json`, and imports Blender `.glb` assets.
   - **Video Studio (`FFmpeg 9.1`):** Rational `30000/1001` DF timeline, Split/Lift/Extract/Ripple/Roll/Slip/Slide, `hqdn3d` beauty & cinematic color grade presets, Ken Burns `zoompan`, chroma key, `-14 LUFS` loudness, Telugu DirectWrite titles, mobile `9:16` safe-zones, and original SHA-256 preservation.
   - **Photo Studio:** Local layered non-destructive engine with YCbCr+HSV skin protection, shirt/region recolor, DSLR bokeh, selective undo, Telugu DirectWrite text, and Photoshop JSX adapter.
4. **Layer 4 — Fast Hybrid AI Reasoning (Cloud Free-Tier Proxy + Optional Local LLM):**
   - **Online (Default, zero user keys needed):** Routes over HTTP/2 to NexPilot's Vercel multi-provider proxy (`11` configured free-tier/optional providers: Groq, SambaNova, Gemini, Cloudflare, Mistral, OpenRouter, NVIDIA, Cohere, Hugging Face, plus Tavily web search) with silent failover and streaming replies.
   - **Offline / Local-Only (Auto-switches when Wi-Fi is off):** Runs deterministic commands + local `Windows.Media.Ocr` + creative engines immediately. Optional local **Ollama (`qwen3:4b`, `think=false`, `keep_alive=30m`)** or **`llama.cpp` (`Qwen3-4B-Q4_K_M.gguf`) + `whisper.cpp` (`ggml-small.bin`)** can be downloaded inside **Download Resources** *(not bundled in installer to keep size small; auto-tuned for 6 GB VRAM / 16 GB RAM laptops)*.

---

## Install & Quick Start (Windows 10/11 x64)

1. Download **`NexPilot-Setup.exe`** (recommended installer) or portable **`NexPilot.exe`**.
2. Verify SHA-256 against **`SHA256SUMS_v18_4.txt`**.
3. Run `NexPilot-Setup.exe` → open **NexPilot** → click the glowing **Start** ring.
4. Click **`Ask NexPilot...`** to type directly, or press **`Ctrl+Alt+Space`** / click the blue mic button to speak Telugu or English. Press **`Ctrl+Alt+F12`** (or say `"Stop"` / `"ఆపు"`) anytime to stop immediately.

---

## Assets to Attach to This GitHub Release
- `NexPilot-Setup.exe` — full Windows x64 installer (embedded `NexPilot.exe`, `FileVersion=18.4.0.0`)
- `NexPilot.exe` — standalone portable Windows x64 executable (`FileVersion=18.4.0.0`)
- `SHA256SUMS_v18_4.txt` — SHA-256 integrity checksums
- *(Optional)* `NEXPilot-Updated-And-Kit-v18.4.zip` — clean source & kit archive (`leaked=0`)

---

## Verified Testing & Honest Limitations
- **Automated Tests:** **`337/337` PASSED** (`0` Failed, `0` Warnings, `0` Errors).
- **Verified locally on Windows 11 x64 (`i5-13450HX`, `15.7 GB RAM`, `RTX 3050 6GB`):**
  - Blender `5.3.1` `.blend` + `.glb` export & reimport (`ok=true`)
  - PhotoStudioEngine non-destructive edit (`origUnchanged=True`, `protectedMae=0.0000`)
  - FFmpeg `9.1` video edit (`origUnchanged=True`, `640×360`, `30 fps`, `45 frames`, `aac`)
  - Unity `6000.6.9f1` project scaffold (`ok=true`; headless `-batchmode` requires a signed-in Unity Hub license)
- **Known Limitations:**
  - Local LLM (`ollama.exe`, `llama-cli.exe`, `whisper-cli.exe`) and offline Telugu SAPI voice packs are **not bundled** inside the installer; online neural Telugu TTS (`NAudio`) works when connected.
  - External GUI editors (Adobe Premiere Pro, DaVinci Resolve, Photoshop, CapCut, VN) must be installed separately by the user.
  - Deployed live Vercel proxy currently runs `17.8.0` until `proxy/` is redeployed.
  - Windows Defender SmartScreen may warn on unsigned community EXEs (normal for self-built open-source releases).

---

## తెలుగు సారాంశం (Quick Telugu Overview)
- **VN Editor `New Project` క్లిక్ బగ్ ఫిక్స్:** `"New Project button click cheyi"`, `"న్యూ ప్రాజెక్ట్ బటన్ క్లిక్ చెయ్"`, `"VN లో New Project క్లిక్ చెయ్"` వంటి ఏ భాష/క్రమంలో చెప్పినా UI Automation → **Local Windows OCR** → Cloud Vision ద్వారా కర్సర్ వెళ్లి నేరుగా క్లిక్ చేస్తుంది.
- **Skydive-స్టైల్ చిన్న టైపింగ్ బార్ & టైప్ ఫిక్స్:** `220×38` కాంపాక్ట్ క్యాప్సూల్ + `"Ask NexPilot..."` మీద క్లిక్ చేసిన వెంటనే టైప్ అయ్యేలా `WS_EX_NOACTIVATE` బగ్‌ను ఫిక్స్ చేశాను; `8×8`→`7×7` స్టేటస్ డాట్ మధ్యలో సరిగ్గా అమర్చబడింది.
- **వేగం:** HTTP/2 కనెక్షన్ పూలింగ్‌తో ప్రాక్సీ రెస్పాన్స్ `360 ms` → **`114 ms` (3.15× వేగం)** కు తగ్గింది.
- **సురక్షితం:** పాస్‌వర్డ్‌లు, బ్యాంకింగ్, పేమెంట్, CAPTCHA వద్ద ఆటోమేటిక్‌గా ఆగుతుంది; `Ctrl+Alt+F12` లేదా `"Stop"` / `"ఆపు"` తో తక్షణమే ఆపవచ్చు.
- **రిలీజ్ నోట్:** `NexPilot-Setup.exe`, `NexPilot.exe`, `SHA256SUMS_v18_4.txt` లను GitHub Releases లో `v18.4.0` ట్యాగ్‌తో అటాచ్ చేయండి.

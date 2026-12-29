# NexPilot v18.3.0 — Computer-Use Desktop Assistant Guide

> **Release:** `18.3.0` (`+0.1` from `18.2.0`)  
> **Build policy:** `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` — **0 Errors, 0 Warnings**  
> **Branch:** `manikanta.dev07` (local only — not pushed or deployed)

---

## 1. Architecture & Pipeline

NexPilot v18.3.0 integrates a modular, user-controlled **Observe → Plan → Act → Verify** pipeline directly into the existing WPF desktop app without replacing any existing Liquid-Glass UI, orb, `#18 Neural Feather Cursor`, login flow, voice flow, Blender, Photo, or Video workflows.

| Module | File | Responsibility |
| :--- | :--- | :--- |
| **Control State** | [ComputerUsePipeline.cs](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/src/NexPilot.Core/ComputerUsePipeline.cs) | Thread-safe `Pause`, `Resume`, `RequestCancel`, `EmergencyStop`, `WaitIfPausedAsync` |
| **Multi-Monitor & DPI Math** | `DisplayGeometryHelper` | Negative-offset virtual desktop normalization (`0..65535`) & DPI logical/physical conversion |
| **Universal App Profiles** | `AppToolProfileCatalog` | Interface/tool hints for Blender, Unity, Video Editors (Premiere/Resolve/CapCut/VN/Kdenlive/VSE), Photo Editors (Photoshop/GIMP/Paint), Browsers, Code Editors, and generic desktop apps |
| **File Preservation** | `SafeFilePreservation` | Non-overwriting `-vN` output naming and `.nexpilot_backups` recoverable original copies |
| **Agent Loop** | [AgentLoopService.cs](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/src/NexPilot.App/AgentLoopService.cs) | Fresh screen + UIA + OCR observation, untrusted text framing, irreversible action gate, Pause/Resume/Stop checks, honest `Unverified` reporting when no change is observed |
| **Permission & Privacy** | [Models.cs](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/src/NexPilot.Core/Models.cs), [PrivacyRedactor.cs](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/src/NexPilot.Core/PrivacyRedactor.cs), [AppLogger.cs](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/src/NexPilot.Core/AppLogger.cs) | Explicit `ScreenControlPermissionGranted` prompt before first autonomous screen/input session; log redaction for API keys (`AIza`, `sk-`, `sk-ant-`, `sk-or-`, `gsk_`, `hf_`, `nvapi-`, `ghp_`, JWTs), Bearer/proxy headers, passwords/OTPs/PINs, cards, and phone numbers |
| **Orb & Active-Control UI** | [OverlayWindow.xaml](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/src/NexPilot.App/OverlayWindow.xaml), [OverlayWindow.xaml.cs](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/src/NexPilot.App/OverlayWindow.xaml.cs) | Compact `288×46` orb bar at rest with aligned `8×8` status dot + halo (color matches live state), `Pause`/`Resume` + Emergency `Stop` buttons shown in `StatusPill` only while an active computer-use task runs; fixed explicit pack URIs (`pack://application:,,,/NexPilot;component/Assets/nexpilot-orb.png`) across `OverlayWindow.xaml` and `LaunchWindow.xaml` |
| **Pooled HTTP/2 Client** | [GeminiClient.cs](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/src/NexPilot.Core/GeminiClient.cs), [MultiProviderAiClient.cs](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/src/NexPilot.Core/MultiProviderAiClient.cs), [CentralBrainClient.cs](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/src/NexPilot.Core/CentralBrainClient.cs) | Shared `SocketsHttpHandler` with HTTP/2 (`RequestVersionOrLower`), `PooledConnectionLifetime = 5m`, keep-alive pings, and GZip/Deflate/Brotli decompression |
| **Proxy Streaming (local)** | [stream.js](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/proxy/api/stream.js), [providers.js](file:///C:/Users/V%20Chandrika/freefall-win/NexPilot/proxy/api/_lib/providers.js) | In-isolate micro-cache lookup (`<5 ms` HIT) + hedged top-2 parallel SSE stream race (cancels losing upstream stream on winning headers) |

---

## 2. Measured Proxy Latency (Before vs After)

### Live Endpoint Probe (`https://nexpilot-proxy.vercel.app/api/health`)
- **Deployed live Vercel version:** **`17.8.0`** (local `proxy/` is now **`18.3.0`** — requires explicit user-approved deploy to go live!).
- **Configured providers on live proxy:** `11` (`gemini`, `groq`, `openrouter`, `cloudflare`, `sambanova`, `mistral`, `nvidia`, `cohere`, `huggingface`, `openai` + `tavily` search; `paidFallbackEnabled: false`).
- **Region:** `bom1` (Mumbai).

| Measurement | HTTP Version | Cold / Req 1 | Warm Req 2 | Warm Req 3 | Warm Avg |
| :--- | :---: | :---: | :---: | :---: | :---: |
| `curl` fresh connection | HTTP/1.1 | `1,076 ms` (DNS `242` + TCP/TLS `187` + isolate `647`) | `280 ms` | `280 ms` | `280.0 ms` |
| `curl` keep-alive reuse | HTTP/1.1 | `322 ms` | `79 ms` | `81 ms` | `80.0 ms` |
| **C# `new HttpClient()` (BEFORE)** | **HTTP/1.1** | `4,919 ms` | `324 ms` | `396 ms` | **`360.0 ms`** |
| **C# `CreatePooledHttpClient` (AFTER)** | **HTTP/2** | `141 ms` (post-warmup) | `103 ms` | **`99 ms`** | **`114.3 ms`** |

**Measured client improvement:** `360.0 ms` → **`114.3 ms`** (**3.15× faster / −68% latency** on warm proxy round trips).  
**Remaining bottlenecks outside client code:**
1. Deployed Vercel proxy still runs `17.8.0` (does not yet have local `providers.js` top-3 hedged text/vision race or new `stream.js` hedged top-2 SSE + micro-cache). Deploying requires explicit user approval (`git push` / `vercel --prod`).
2. Free-tier upstream providers still impose RPM/RPD quotas and cold serverless isolate startup (`~650 ms` on Vercel `bom1`).

---

## 3. Local Model Hardware & Status

- **Hardware:** `13th Gen Intel Core i5-13450HX` (16 logical cores), `15.7 GB RAM`, `NVIDIA GeForce RTX 3050 6GB Laptop GPU` (`6,144 MiB` VRAM).
- **Recommended tier:** `Balanced` (`qwen3:4b` via Ollama or `Qwen3-4B-Q4_K_M.gguf` via `llama.cpp`, `keep_alive="30m"`, `think=false`, `num_predict=256`, `num_ctx=2048`).
- **Installed status on this PC:** Neither `ollama.exe`, `llama-cli.exe`, `whisper-cli.exe`, nor model blobs are currently installed (only an empty `.ollama/models/manifests-v2/...` stub exists). NexPilot optimizes `LocalOllamaClient` with pooled HTTP/2 (`CreatePooledHttpClient`), `220 ms` TCP probe, `20 s` model cache, and `think=false`, and waits for explicit user confirmation before downloading or installing any model or runtime.

---

## 4. App Coverage & Verified Smoke Test Matrix

| App / Area | Installed on This PC | Verified Result (`v18.3.0`) | Honest Limitations |
| :--- | :---: | :--- | :--- |
| **NexPilot Core + Tests** | Yes | **`323/323` unit & integration tests PASSED** (`0` warnings/errors) | — |
| **Orb UI & Visual Assets** | Yes | `nexpilot-orb.png` (`512×512`) & `nexpilot.ico` verified; explicit pack URI fixed in `OverlayWindow.xaml` & `LaunchWindow.xaml`; Ready / Active / Paused PNGs inspected | Test harness skips spawning `System.Speech` PowerShell child in headless sandbox |
| **Blender `5.3.1`** | Yes | `BuildModel` (`oak_table_v183.blend` `93,831 B`, `oak_table_v183.glb` `8,336 B`, `reimportOk=true`, `preview.png` `932,904 B`) | Headless sandbox logs harmless `extensions/user_default` WinError 5 warnings |
| **Unity `6000.6.9f1`** | Yes | Project scaffold verified (`ProjectVersion.txt`, `manifest.json`, `Assets/Scripts/*.cs`, `NexPilotSceneBuilder.cs`) | Headless `-batchmode` stopped at `[Licensing::Module] Licensing is not yet initialized` in sandbox (requires signed-in Unity Hub license for Play/scene build tests) |
| **Video (`FFmpeg 9.1` + `VideoStudioEngine`)** | Yes | Non-destructive trim/eq/`loudnorm` verified: `VIDEO_ORIG_UNCHANGED=True`, `640×360`, `30 fps`, `45 frames`, `1.500s`, `aac` | External GUI editors (Premiere Pro, DaVinci Resolve, CapCut, VN, Kdenlive) are not installed on this PC |
| **Photo (`PhotoStudioEngine`)** | Yes | `origUnchanged=True` (SHA-256 verified), `protectedMae=0.0000`, `preview_v1.png` (`400×400`) | Adobe Photoshop is not installed on this PC (JSX adapter ready when installed) |
| **Voice I/O** | 2 mic devices detected | `VOICE_MICS: count=2`, `HasTeluguScript("నమస్కారం!") == True`, instant `<5 ms` greeting, immediate `Stop()`/`EmergencyStop()` path | Offline Telugu SAPI voice pack is not installed; online neural Telugu TTS (`NAudio`) requires internet when speaking Telugu |
| **Generic Desktop Apps** | Any | Universal UIA control lookup → Windows OCR → vision fallback via `AppToolProfileCatalog.Resolve(...)` | Cannot claim universal 100% compatibility for un-tested third-party apps; unverified steps report `Unverified` honestly |

---

## 5. Reproducible Manual Verification Steps

1. **Startup & Orb Interface:** Launch `artifacts/app_v18_3/NexPilot.exe` → verify splash, login, glowing Start ring, and compact `288×46` orb bar (`nexpilot-orb.png` visible inside blue sphere rim, aligned `8×8` green status dot next to `"Message NexPilot..."` and blue mic button).
2. **Permission Gate & Pause/Resume/Stop:** Issue a multi-step desktop goal (e.g., `"open notepad and write hello"`) → verify the explicit Screen & Input Permission prompt appears once, `StatusPill` displays `Pause` + `Stop`, test `Pause` → `Resume`, and test `Ctrl+Alt+F12` emergency stop.
3. **Voice Round Trip:** Click the blue mic button (or press `Ctrl+Alt+Space`), say `"హాయ్"` → verify spoken Telugu greeting + immediate interruption via `Stop` or `Ctrl+Alt+F12`.
4. **Blender Workflow:** Ask `"create an oak table in Blender"` → confirm `.blend`, `.glb`, and preview render appear under `Documents\NexPilot\BlenderProjects\`.
5. **Unity Workflow:** Ask `"create a racing car Unity game"` → open the generated project from Unity Hub (`6000.6.9f1`) with an active Unity license, verify `Assets/Scenes/Main.unity` auto-builds via `NexPilotSceneBuilder`, and press **Play**.
6. **Photo & Video Workflows:** Edit a disposable photo/video copy → confirm the original file's SHA-256 is unchanged and output opens cleanly.
7. **Deploy Updated Proxy (Optional — User Approval Required):** Review `proxy/api/stream.js`, `proxy/api/_lib/providers.js`, and `proxy/api/health.js`, then run `vercel --prod` from `proxy/` (or push branch) to upgrade live Vercel from `17.8.0` → `18.3.0`.

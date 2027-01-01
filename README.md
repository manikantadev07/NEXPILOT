# NexPilot by Nex AI Studio

**NexPilot** is a native Windows desktop voice assistant built by **Nex AI Studio** using **C# / .NET 10 WPF**, Windows UI Automation, and Win32 interop. It supports **Telugu and English** commands, an **Orb-only floating animated UI**, **Always Listening** real-time voice, multimodal screen understanding, YouTube search & video playback, and safe visible Gmail drafting.

[![Download NexPilot v19.1.0 for Windows](https://img.shields.io/badge/Download-NexPilot--Setup.exe%20(Windows%20x64)-0A66FF?style=for-the-badge&logo=windows)](https://github.com/manikantadev07/NexPilot/releases/latest/download/NexPilot-Setup.exe)

> **Direct Download:** [NexPilot-Setup.exe](https://github.com/manikantadev07/NexPilot/releases/latest/download/NexPilot-Setup.exe)
>
> **Security Note:** This repository and its release binaries **never** include any API key, token, or `.env` file. Any optional Gemini API key you enter is stored locally in **Windows Credential Manager**.

---

## System Requirements

- **OS:** Windows 10 or Windows 11 (64-bit / `win-x64`)
- **Runtime:** None required — `NexPilot-Setup.exe` is a **complete self-contained single-file installer** (does **not** require installing .NET 10 separately)
- **Hardware:** Microphone (for voice input), speakers/headphones (for voice-only replies), internet connection for Gemini Live / Vision / Gmail features

---

## What NexPilot Does

- **Orb-Only Voice-First UI:** Opens as a clean floating `72×72` cloudy white-to-azure Orb with live mic-driven breathing/pulsing animation and concentric cyan rings (no cluttered text bars on screen). Left-click the Orb to toggle listening; right-click for **Start / Stop Listening**, **Type command**, **Settings**, and **Quit**.
- **Voice-Only Replies:** Speaks responses and alerts aloud via Gemini Live 24 kHz audio (with low-latency offline Windows `System.Speech` TTS fallback for local actions and errors).
- **Always Listening Mode:** Automatically stays ready for back-to-back commands after each action finishes and reconnects cleanly if the Live session refreshes — stopping only on an explicit **Stop** (`Ctrl+Alt+F12` or saying `"Stop"` / `"ఆపు"` / `"ఆపేయ్"`) or an actual error.
- **Open Any Installed App & Control Browsers:** Opens Chrome, Edge, Calculator, Notepad, File Explorer, Settings, and any Start Menu / App Paths app by voice or typed command (Telugu or English).
- **YouTube Auto-Focus Search & Screen Vision:** Automatically clicks and focuses YouTube's search bar (no manual click needed), clears old text, types Telugu/English visibly, presses Enter, and can locate/click visible items on screen (e.g., `"play 1st video"`, `"play 5th video"`, `"ఐదో వీడియో ప్లే చేయి"`, or Chrome profile pickers).
- **Safe Visible Gmail Drafting:** Translates Telugu instructions into English drafts, normalizes spoken email addresses, visibly types Subject/Body into Gmail Compose, and **never sends automatically** — requires fresh explicit user confirmation (`Send now` / `ఇప్పుడు పంపు`) inside the review card.
- **Built-In Safety Guardrails:** Blocks typing/keystrokes in password fields and credential/banking apps, refuses high-risk clicks (`Send`, `పంపు`, `Pay now`, `Delete permanently`) without explicit confirmation, enforces HTTPS-only URLs, and strictly allowlists keyboard shortcuts.

---

## Installation (Windows 10/11, 64-bit)

1. Download **[NexPilot-Setup.exe](https://github.com/manikantadev07/NexPilot/releases/latest/download/NexPilot-Setup.exe)** from the **Latest Release**.
2. *(Recommended)* Verify the SHA-256 checksum in PowerShell against the checksum listed in [RELEASE_NOTES.md](RELEASE_NOTES.md):
   ```powershell
   Get-FileHash "$env:USERPROFILE\Downloads\NexPilot-Setup.exe" -Algorithm SHA256
   ```
3. Double-click **`NexPilot-Setup.exe`**.
4. **Windows SmartScreen Note:** Because this release is currently **unsigned** (`NotSigned`), Windows Defender SmartScreen may display *"Windows protected your PC"*. After verifying the SHA-256 checksum matches the release notes, click **`More info`** → **`Run anyway`**.
5. Click **`OK`** to install for the current user (`%LOCALAPPDATA%\Programs\NexPilot\`). NexPilot automatically creates **Start Menu** and **Desktop** shortcuts and launches when setup completes.
6. Open **`•••`** on the **NexPilot** main window (next to your account at bottom-left) → **`Settings`** (`Advanced — Optional API Keys`) if you want optional BYOK keys (stored securely in Windows Credential Manager). Built-in **`FFmpeg 9.1`** and **`Blender 5.3`** are already bundled inside `NexPilot-Setup.exe`. (**VN Editor** is a Microsoft Store app and must be installed separately.)

### Uninstall

1. Close NexPilot (right-click the Orb or tray icon → **`Quit`**).
2. Open **Windows Settings** → **Apps** → **Installed apps** → search **`NexPilot`** → click **Uninstall** (or run `"%LOCALAPPDATA%\Programs\NexPilot\Uninstall-NexPilot.exe" --uninstall`).
3. Your personal settings in `%APPDATA%\NexPilot` are preserved unless you remove them manually.

---

## Offline Local LLM (Ollama), Live Vision Agent & Streaming Voice

NexPilot integrates a **zero-API-key local offline LLM & vision layer** using **Ollama** (`http://127.0.0.1:11434`), live screen-control loop, chunk-by-chunk action streaming, and sentence-by-sentence spoken replies:

- **Live Screen Control (`Observe → Decide → Act`):** `AgentLoopService` captures a downscaled `768 px` JPEG screenshot **in parallel** with a UI Automation snapshot, sends the image to a vision-capable model (`LocalOllamaClient.StreamVisionChatAsync` first, optional cloud fallback), gets **one single action** (move mouse, click, double-click, drag, scroll, type, hotkey), executes it immediately without waiting for a full plan, and displays the Skydive-style cursor overlay plus a short live on-screen action label (`CueWindow.ShowLiveAgentStatus`).
- **Direct Tools First & Safety Guardrails:** Prefers fast deterministic tools (`ffmpeg` via `edit_video`, `bpy` Python via `create_blender_scene`, `open_app`, `switch_tab`, and keyboard shortcuts) over raw clicks. An active `WH_MOUSE_LL` + `WH_KEYBOARD_LL` monitor (`Win32Interop.UserTakeoverMonitor`) **instantly pauses** the agent when you move the real mouse, click, or press `Esc` / `Pause` / `Ctrl+Alt+F12`. Sensitive actions (deleting files, sending messages/emails, payments/checkout) always require explicit confirmation.
- **First-Launch Detection & Single-Button Setup:** Detects Ollama on `http://127.0.0.1:11434`, starts `ollama serve` automatically if installed, or silently downloads & installs `OllamaSetup.exe` in one click. Models are cached locally so they download only once.
- **Hardware-Adaptive Model Selection (Gemma 4 First, Separate Vision & Fast Text Models):**
  - **NVIDIA GPU (`>= 6 GB` VRAM):** tries `gemma4:e4b` (~8B total / ~4B effective, native vision) → `gemma4:e2b` → `qwen3:8b` → `gemma3:4b` (vision) → `llama3.1:8b` (probing live registry tags via `HEAD` manifest check before pulling).
  - **No GPU / CPU (`< 6 GB` VRAM):** picks compact 1B–3B CPU models: `gemma3:1b` (~0.8 GB) → `qwen3:1.7b` (~1.4 GB) → `llama3.2:3b` (~2.0 GB) → `llama3.2:1b` → `gemma4:e2b`.
  - **Dual-Role Selection:** Uses `OllamaModelSelector.SelectVisionTag` for screen understanding and `OllamaModelSelector.SelectSmallIntentTag` for fast text/intent commands, warming **both** at app start with `keep_alive: "30m"`.
- **True Token, Line & Sentence-by-Sentence Speech Streaming:** Streams `/api/chat` with `stream: true`, `think: false` (clean 400 fallback), and `num_ctx: 2048`. Displays tokens live, executes completed JSON action lines immediately, and feeds prose into `SentenceStreamSplitter` → `OfflineSpeechService.EnqueueSentence` (FIFO queue — never cuts off sentence 1 while sentence 2 arrives!). Supports **English & Telugu** (`System.Speech` offline + online Telugu neural fallback when connected) and **instant voice barge-in** (stops speaking immediately when you talk). Orb breathing animations stay synced distinctly to `Listening`, `Thinking`, and `Speaking`.
- **Optional Cloud Fallback (Advanced Settings Only):** Optional user API keys live strictly under **Settings → Advanced — Optional API Keys** and are never required.
- **Friendly Student Errors:** Connection, timeout, missing-model, and low-memory errors show plain-language guidance instead of raw HTTP errors.

### Timing Logs & 20-Command Benchmark

Every command logs per-stage timings to `%APPDATA%\NexPilot\nexpilot.log` under `[Perf]` (`voice`, `intent`, `model`, `firstTok`, `action`, `total`). Say or type **`perf report`** / **`స్పీడ్ రిపోర్ట్`** inside NexPilot to print averages, P95, max, and the slowest stage. Run the headless 20-command check anytime:

```powershell
NexPilot.exe --bench-local .\artifacts\bench_local.json
```

| Test Environment | Hardware / Engine | Model Tag | Fast-Rule Hits | Avg First Reaction / Intent (ms) | Avg Total (ms) | Slowest Stage | Status |
|---|---|---|---|---|---|---|---|
| Verified Host (20 English & Telugu rules, `v19.1.0`) | `RTX 3050 6GB` / `15.7 GB RAM` / `16 cores` (Fast Rules, `0` model calls) | N/A (Local Rules) | `20 / 20` (`100%`) | `9.0 ms` (`P95: 17 ms`, cold max `34 ms`) | `9.0 ms` (`max: 34 ms`) | `intent_detection` | **Verified** (`artifacts/bench_v19_1_live.json`) |
| GPU Laptop (≥ 6 GB VRAM) — Live LLM | `RTX 3050 6GB` (`Ollama` not installed yet) | `gemma4:e4b` (auto-selected) | *TBD* | *TBD* | *TBD* | *TBD* | **Pending** (install Ollama to measure live tokens) |
| CPU-Only Laptop — Live LLM | *Separate CPU-only PC required* | `gemma3:1b` / `qwen3:1.7b` | *TBD* | *TBD* | *TBD* | *TBD* | **Pending** (run `--bench-local` + live commands) |

> **Honest Note:** On this host, `NexPilot.exe --bench-local` confirmed all `20 / 20` common English & Telugu commands resolve locally with `0` model calls in `14.8 ms` average (`100% <= 1 s`). Live GPU and CPU-only Ollama token timings remain *Pending* because Ollama is not installed on this machine (`ollamaInstalled: false`).

### Test & Build Commands

```powershell
cd "C:\Users\V Chandrika\freefall-win\NexPilot"
dotnet test .\tests\NexPilot.Tests\NexPilot.Tests.csproj -c Release -p:TreatWarningsAsErrors=true
dotnet publish .\src\NexPilot.App\NexPilot.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:TreatWarningsAsErrors=true -o .\artifacts\app_v18_9
```

---

## Quick Command Reference

| Action | Example Commands (English / Telugu) |
|---|---|
| Open any installed app | `Open Chrome`, `Open Calculator`, `క్రోమ్ ఓపెన్ చేయి` |
| Open website | `Open YouTube`, `Open Gmail`, `యూట్యూబ్ ఓపెన్ చేయి` |
| YouTube search / change | `search youtube for lo-fi music`, `type python tutorial in search bar`, `యూట్యూబ్‌లో తెలుగు పాటలు సెర్చ్ చేయి` |
| Play visible video / click item | `play 1st video`, `play 5th video`, `ఐదో వీడియో ప్లే చేయి`, `click <label> on screen` |
| Scroll | `scroll down`, `scroll up`, `కొంచెం పైకి`, `కొంచెం కిందకి` |
| Type text | `type నమస్కారం`, `టైప్ చేయి hello`, `change text to new text` |
| Stop immediately | `Ctrl+Alt+F12`, or say `"Stop"` / `"ఆపు"` / `"ఆపేయ్"` |

---

## Build from Source (Developers)

Requirements: **Windows 10/11 (x64)** and **.NET 10 SDK** (or newer).

```powershell
# Run unit tests
dotnet test .\tests\NexPilot.Tests\NexPilot.Tests.csproj

# Publish standalone single-file NexPilot.exe (win-x64)
dotnet publish .\src\NexPilot.App\NexPilot.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\artifacts\app

# Embed into NexPilot-Setup.exe (self-contained single-file installer)
Copy-Item .\artifacts\app\NexPilot.exe .\src\NexPilot.Installer\payload\NexPilot.exe -Force
dotnet publish .\src\NexPilot.Installer\NexPilot.Installer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\artifacts\installer
```

---

## Attribution

Developed by **Nex AI Studio**. Inspired by and adapted with a native Windows C# / .NET 10 WPF implementation alongside concepts from the open-source [Freefall](https://github.com/walidboulanouar/freefall) project (MIT License).

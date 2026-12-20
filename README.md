# NexPilot by Nex AI Studio

**NexPilot** is a native Windows desktop voice assistant built by **Nex AI Studio** using **C# / .NET 10 WPF**, Windows UI Automation, and Win32 interop. It supports **Telugu and English** commands, an **Orb-only floating animated UI**, **Always Listening** real-time voice, multimodal screen understanding, YouTube search & video playback, and safe visible Gmail drafting.

[![Download NexPilot v1.0.0 for Windows](https://img.shields.io/badge/Download-NexPilot--Setup.exe%20(Windows%20x64)-0A66FF?style=for-the-badge&logo=windows)](https://github.com/manikantadev07/NexPilot/releases/latest/download/NexPilot-Setup.exe)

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
6. Right-click the **NexPilot Orb** (or the system tray icon) → **`Settings`** → expand **`Setup, Microphone, Gemini API & Gmail`** to select your microphone, preferred browser (`Chrome` / `Edge`), optional Address Book contacts, and your own **Gemini API key** (stored securely in Windows Credential Manager) → click **`Save`** → **`Test`** → **`Done`**.

### Uninstall

1. Close NexPilot (right-click the Orb or tray icon → **`Quit`**).
2. Open **Windows Settings** → **Apps** → **Installed apps** → search **`NexPilot`** → click **Uninstall** (or run `"%LOCALAPPDATA%\Programs\NexPilot\Uninstall-NexPilot.exe" --uninstall`).
3. Your personal settings in `%APPDATA%\NexPilot` are preserved unless you remove them manually.

---

## Offline Commands & Ollama (Local AI) Notes

- **Zero-Key Offline Commands in `NexPilot-Setup.exe`:** Basic typed commands such as `Open Calculator`, `Open Chrome`, `Open YouTube`, `scroll down`, `కొంచెం పైకి`, `type <text>`, and `Stop` work immediately with **no API key and no Ollama required**.
- **Voice, Screen Vision & AI Drafting in `NexPilot-Setup.exe`:** Real-time voice (`gemini-live-1`), screen understanding (`gemini-helium` Vision), and Telugu-to-English email drafting use your own optional **Gemini API key** configured locally in Settings.
- **Offline Local LLM via Ollama (Optional / Not Bundled):** This C# / .NET 10 `NexPilot-Setup.exe` installer does **not** bundle or connect directly to Ollama. If you want a fully offline local vision/LLM agent with zero cloud API keys (for example, using the companion Python `freefall` CLI / local Ollama workflow):
  1. Download and install **Ollama** for Windows from [https://ollama.com/download](https://ollama.com/download).
  2. Start the Ollama desktop app so its local server is reachable at `http://localhost:11434/v1`.
  3. Pull a compact local vision-capable model in PowerShell:
     ```powershell
     ollama pull gemma3:4b
     ```
  4. Verify it is installed and ready:
     ```powershell
     ollama list
     ```
  5. Point your Ollama-compatible client (such as the upstream `freefall` Python CLI) to `provider = "ollama:gemma3:4b"`.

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

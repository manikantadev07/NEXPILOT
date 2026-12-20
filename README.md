# NexPilot — Windows Voice Assistant (Telugu & English)

**NexPilot** is a native Windows desktop voice assistant built with **C# / .NET 10 WPF**, Windows UI Automation, and Win32 interop. It supports **Telugu and English** commands, floating reference-matched UI overlays, **Always Listening** real-time voice (Gemini Live), multimodal screen understanding, YouTube search & video playback, and safe visible Gmail drafting.

> **Security Note:** This repository and its releases **never** bundle any API key or credential. Every user configures their own optional Gemini API key locally inside **Settings**, where it is stored encrypted in **Windows Credential Manager**.

---

## Features

- **Floating Glass Overlay**: Cloudy white-to-azure orb with smooth states (`Ready`, `Listening` with live mic-driven waveform bars, `Opening`, `Thinking`, `Typing`, `Scrolling`, `Waiting for confirmation`, `Done`, `Interrupted`, `Error`).
- **Always Listening Mode**: Once voice is active, NexPilot automatically returns to `Listening` after each action and silently reconnects if the Live session refreshes — stopping only on an actual error or explicit `Stop` / `X` / `Ctrl+Alt+F12` / spoken `"Stop"` (`"ఆపు"`).
- **Works Offline for Local Commands**: Typed commands like `Open Calculator`, `Open Chrome`, `Open YouTube`, `scroll down`, `కొంచెం పైకి`, and `type <text>` work immediately with **no API key**.
- **YouTube Control (Telugu & English)**:
  - Search or change search bar visibly: `"search youtube for telugu songs"`, `"change search to python tutorial"`, `"యూట్యూబ్‌లో తెలుగు పాటలు సెర్చ్ చేయి"`.
  - Play a video directly from the visible YouTube screen using vision: `"play first video"`, `"మొదటి వీడియో ప్లే చేయి"`.
- **Safe Gmail Drafting**:
  - Drafts emails from Telugu or English instructions, resolves contacts from your Address Book, normalizes spoken email addresses, and **visibly types** the draft in Gmail Compose.
  - **Never sends emails automatically** — requires fresh explicit confirmation (`Send now` / `ఇప్పుడు పంపు`) inside the review card.
- **Safety Guardrails**:
  - Blocks typing/keypresses in password fields and credential/banking apps.
  - Refuses high-risk clicks (`Send`, `పంపు`, `Pay now`, `Delete permanently`) without explicit confirmation.
  - Strict allowlist for keyboard shortcuts and HTTPS-only URLs.

---

## Download & Install (Windows x64)

1. Go to the **Releases** section of this GitHub repository.
2. Download `NexPilot-Setup.exe` (or standalone `NexPilot.exe`).
3. Verify the file checksum against `SHA256SUMS` using PowerShell:
   ```powershell
   Get-FileHash .\NexPilot-Setup.exe -Algorithm SHA256
   ```
4. Run `NexPilot-Setup.exe`.
   > Note: Binaries are currently **unsigned** (`NotSigned`). Windows SmartScreen may show a warning on first run — click **More info → Run anyway** only if you trust the release and verified its SHA-256 hash.

---

## First-Time Setup

1. Launch **NexPilot** from your **Desktop** shortcut or **Start Menu**.
2. Right-click the **NexPilot** icon in the **Windows System Tray** (bottom-right `^` near the clock) → **Settings**.
3. Expand **`Setup, Microphone, Gemini API & Gmail`**:
   - Paste your own **Gemini API key** (stored locally in Windows Credential Manager) → click **Save** → click **Test**.
   - Select your **Microphone**, **Preferred browser** (`Chrome` or `Edge`), and optional **Address Book** contacts (`name = email@example.com`).
4. Click **Done**.

---

## Quick Command Reference

| Action | Example Commands (English / Telugu) |
|---|---|
| Open any app | `Open Chrome`, `Open Calculator`, `క్రోమ్ ఓపెన్ చేయి` |
| Open website | `Open YouTube`, `Open Gmail`, `యూట్యూబ్ ఓపెన్ చేయి` |
| YouTube search / change | `search youtube for lo-fi music`, `change search to news`, `యూట్యూబ్‌లో తెలుగు పాటలు సెర్చ్ చేయి` |
| Play visible video | `play first video`, `మొదటి వీడియో ప్లే చేయి` |
| Scroll | `scroll down`, `scroll up`, `కొంచెం పైకి`, `కొంచెం కిందకి` |
| Type text | `type నమస్కారం`, `టైప్ చేయి hello`, `change text to new text` |
| Click control | `click Search`, `click <label> on screen`, `స్క్రీన్ మీద <label> క్లిక్ చేయి` |
| Stop immediately | `Ctrl+Alt+F12`, red-square **Stop** button, or say `"Stop"` / `"ఆపు"` / `"ఆపేయ్"` |

---

## Build from Source

Requirements: **Windows 10/11 (x64)** and **.NET 10 SDK** (or newer).

```powershell
# Run unit tests
dotnet test .\tests\NexPilot.Tests\NexPilot.Tests.csproj

# Publish standalone single-file NexPilot.exe (win-x64)
dotnet publish .\src\NexPilot.App\NexPilot.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\artifacts\app
```

---

## Attribution & License

Inspired by and adapted with Windows-native C#/.NET implementation alongside concepts from the open-source [Freefall](https://github.com/walidboulanouar/freefall) project (MIT License). Do not commit personal API keys, `settings.json`, or generated build binaries to source control.
# NEXPILOT

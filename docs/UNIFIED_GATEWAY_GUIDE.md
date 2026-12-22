# NexPilot V13 — Unified Multi-Provider Cloud AI Gateway & Diagnostics Guide

## 1. Root Cause Analysis: `Win32.PhysicalMouseMove` & `CredentialManager.RoundTrip`

Both failures observed in the automated development environment were traced directly to **Windows process integrity level**, NOT a bug in `Win32Interop.cs` or `CredentialStore.cs`:

- **Measured Process Integrity:** `Low Mandatory Level` (`S-1-16-4096`, `SessionId: 6`).
- **`Win32.PhysicalMouseMove`:** Under **Windows UIPI (User Interface Privilege Isolation)**, a **Low Integrity** process is forbidden by the Windows kernel from injecting mouse/keyboard events into Medium/High integrity desktop windows.
- **`CredentialManager.RoundTrip` (`Win32 error 5` / `ERROR_ACCESS_DENIED`):** Windows restricts Low-integrity sandboxed processes from writing to the user's Medium-integrity Windows Credential Vault.

### Fixes Implemented in V13
- **`Win32Interop.SendMouseMoveAbsoluteChecked` & `SendScrollChecked`:** Now inspect actual `SendInput` event counts, `SetCursorPos` return value, and `Marshal.GetLastWin32Error()` instead of ignoring failures.
- **`Win32Interop.GetCurrentProcessIntegrityLevel` & `GetCurrentSessionId`:** Accurately reports whether a test failed due to a real bug (`FAILED`) vs. sandbox/UIPI restriction (`BLOCKED`).
- **`WindowsCredentialStore` Windows DPAPI Fallback:** Uses `advapi32!CredWriteW` first and automatically falls back to **Windows DPAPI (`crypt32!CryptProtectData`, `CurrentUser` scope)** if Credential Manager returns Access Denied (`error 5`). Administrator-managed AI API keys remain **exclusively** in **Supabase Edge Function Secrets**.
- **Standalone Real-Desktop Verification Tool:** **`NexPilot-DesktopTest.exe`** (`artifacts/desktop_test/NexPilot-DesktopTest.exe`) lets you test real cursor glide, left click, right click, scroll wheel, drag-and-drop, Credential Manager, and DPAPI on your normal Medium-integrity Windows desktop **with no admin privileges required**.

### How to Run `NexPilot-DesktopTest.exe` on Your Laptop
1. Double-click **`NexPilot-DesktopTest.exe`** (from `artifacts/desktop_test/`).
2. Click **`Run All Real Desktop Tests`** and do **not** touch your mouse for ~3 seconds.
3. The window displays exact **`PASSED` / `FAILED` / `BLOCKED` / `NOT TESTED`** results and saves `nexpilot-desktop-test-report.json` beside the executable.

---

## 2. Unified Multi-Provider Cloud AI Gateway (Supabase Edge Functions)

Run SQL migrations in **Supabase SQL Editor** in order:
1. `supabase/schema.sql`
2. `supabase/quota_schema.sql`
3. `supabase/v11_auth_history.sql`
4. `supabase/v12_central_platform.sql`
5. `supabase/v13_unified_gateway.sql`

Configure **whichever providers you want** as **Supabase Edge Function Secrets** (none are required to all be set; `FREE_ONLY_MODE` is ON by default):

| Provider | Secret Name(s) | Free-Only Default | Adapter |
|---|---|---|---|
| **Google Gemini** | `GEMINI_API_KEY` | Eligible | Native `gemini` |
| **Groq** | `GROQ_API_KEY` | Eligible | OpenAI-compatible |
| **OpenRouter** | `OPENROUTER_API_KEY` | Eligible (`:free` models only) | OpenAI-compatible |
| **Cloudflare Workers AI** | `CLOUDFLARE_ACCOUNT_ID` + `CLOUDFLARE_API_TOKEN` | Eligible | Native `cloudflare` |
| **Mistral AI** | `MISTRAL_API_KEY` | Eligible | OpenAI-compatible |
| **NVIDIA NIM** | `NVIDIA_API_KEY` | Eligible (trial credits) | OpenAI-compatible |
| **SambaNova** | `SAMBANOVA_API_KEY` | Eligible | OpenAI-compatible |
| **Cohere** | `COHERE_API_KEY` | Eligible (non-commercial trial) | Native `cohere` |
| **Hugging Face Router** | `HF_API_TOKEN` | Eligible | OpenAI-compatible |
| **OpenAI** | `OPENAI_API_KEY` | Blocked in `FREE_ONLY_MODE` | OpenAI-compatible |
| **Anthropic Claude** | `ANTHROPIC_API_KEY` | Blocked in `FREE_ONLY_MODE` | Native `anthropic` |

Deploy both Edge Functions:
```powershell
npx supabase login
npx supabase link --project-ref <YOUR-PROJECT-REF>
npx supabase functions deploy ai-brain
npx supabase functions deploy admin-api
```

Open **`admin-dashboard/index.html`**, sign in with your promoted Admin account, and monitor connected secrets, provider health, remaining quotas, **`FREE_ONLY_MODE`**, PII redaction, model discovery (`Models` button), user blocking, and **Emergency Shutdown** — all without rebuilding `NexPilot.exe`.

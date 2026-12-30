<#
.SYNOPSIS
  One-time connected staging script for NexPilot Local-Only Offline Bundle (Zero API keys, zero tokens).
  Downloads pinned multilingual Whisper (`ggml-small.bin`) and local planner (`Qwen3-4B-Q4_K_M.gguf`),
  verifies exact SHA-256 checksums, and writes a clean `manifest.json` ready for USB/offline copy.

.USAGE
  powershell -ExecutionPolicy Bypass -File tools\offline\stage_offline_bundle.ps1 -OutDir "$env:LOCALAPPDATA\NexPilot\OfflineModels"
#>
param(
    [string]$OutDir = (Join-Path $env:LOCALAPPDATA "NexPilot\OfflineModels"),
    [switch]$SkipDownload
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $OutDir "runtime_whisper") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $OutDir "runtime_llama") | Out-Null

$models = @(
    @{
        id       = "whisper-small-multilingual"
        role     = "stt"
        fileName = "ggml-small.bin"
        url      = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.bin"
        sha256   = "1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b"
        notes    = "Multilingual ggml-small.bin (Telugu, Hindi, English). Never substitute small.en."
    },
    @{
        id       = "qwen3-4b-q4km-planner"
        role     = "planner"
        fileName = "Qwen3-4B-Q4_K_M.gguf"
        url      = "https://huggingface.co/Qwen/Qwen3-4B-GGUF/resolve/main/Qwen3-4B-Q4_K_M.gguf"
        sha256   = "7485fe6f11af29433bc51cab58009521f205840f5b4ae3a32fa7f92e8534fdf5"
        notes    = "Local llama.cpp GGUF planner via redirected stdio (no Ollama daemon or localhost port)."
    }
)

$manifestEntries = @()
foreach ($m in $models) {
    $dest = Join-Path $OutDir $m.fileName
    if (-not (Test-Path $dest) -and -not $SkipDownload) {
        Write-Host "Downloading $($m.fileName)..."
        Invoke-WebRequest -Uri $m.url -OutFile $dest -UseBasicParsing
    }

    if (Test-Path $dest) {
        $actual = (Get-FileHash -Path $dest -Algorithm SHA256).Hash.ToLowerInvariant()
        $ok = ($actual -eq $m.sha256)
        if (-not $ok) {
            throw "SHA-256 mismatch for $($m.fileName)! Expected $($m.sha256), got $actual"
        }
        $bytes = (Get-Item $dest).Length
        Write-Host "VERIFIED $($m.fileName) ($bytes bytes) SHA-256 OK"
        $manifestEntries += @{
            id       = $m.id
            role     = $m.role
            fileName = $m.fileName
            bytes    = $bytes
            sha256   = $actual
            verified = $true
            notes    = $m.notes
        }
    } else {
        Write-Warning "Missing $($m.fileName) at $dest"
        $manifestEntries += @{
            id       = $m.id
            role     = $m.role
            fileName = $m.fileName
            bytes    = 0
            sha256   = $m.sha256
            verified = $false
            notes    = $m.notes
        }
    }
}

$manifest = @{
    appVersion = "18.6.0"
    mode       = "LocalOnly"
    stagedUtc  = (Get-Date).ToUniversalTime().ToString("o")
    notes      = "Contains ZERO API keys, tokens, or cloud credentials. Place whisper-cli.exe in runtime_whisper\ and llama-cli.exe in runtime_llama\."
    models     = $manifestEntries
}

$manifestPath = Join-Path $OutDir "manifest.json"
$manifest | ConvertTo-Json -Depth 5 | Set-Content -Path $manifestPath -Encoding UTF8
Write-Host "Manifest written to $manifestPath"

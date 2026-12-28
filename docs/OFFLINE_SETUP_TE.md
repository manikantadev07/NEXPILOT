# NexPilot V18.0 — ఆఫ్‌లైన్ లోకల్-ఓన్లీ సెటప్ గైడ్

ఈ గైడ్ ద్వారా NexPilot ను **ఎలాంటి API కీలు, లాగిన్, ప్రాక్సీ, Ollama సర్వర్, లేదా ఇంటర్నెట్ లేకుండా** పూర్తిగా మీ కంప్యూటర్‌లోనే నడపవచ్చు.

## 1. అవసరమైనవి (Offline Bundle ఫోల్డర్)
డిఫాల్ట్ ఫోల్డర్:
`%LOCALAPPDATA%\NexPilot\OfflineModels\`

ఒక్కసారి ఇంటర్నెట్ ఉన్న పీసీలో కింది కమాండ్‌తో మోడళ్లను డౌన్‌లోడ్ చేసి SHA-256 హ్యాష్ చెక్ చేసుకోవచ్చు:

```powershell
powershell -ExecutionPolicy Bypass -File tools\offline\stage_offline_bundle.ps1
```

### Pinned మోడళ్లు (ఎట్టి పరిస్థితుల్లోనూ `small.en` వాడకూడదు!)
| రోల్ | ఫైల్ పేరు | SHA-256 | గమనిక |
| :--- | :--- | :--- | :--- |
| **Speech (STT)** | `ggml-small.bin` | `1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b` | తెలుగు, హిందీ, ఇంగ్లీష్ మల్టీలింగ్వల్ |
| **Planner (LLM)** | `Qwen3-4B-Q4_K_M.gguf` | `7485fe6f11af29433bc51cab58009521f205840f5b4ae3a32fa7f92e8534fdf5` | `llama-cli.exe` stdio ద్వారా (పోర్ట్/సర్వర్ లేదు) |
| **Optional Telugu Pack** | `vosk-model-small-te-0.42` | మానిఫెస్ట్‌లో తనిఖీ | ఐచ్ఛిక నాన్-OpenAI ప్యాక్ |

## 2. బైనరీలు ఉంచాల్సిన స్థలాలు
- `whisper-cli.exe` (మరియు దాని DLLలు) → `OfflineModels\runtime_whisper\`
- `llama-cli.exe` (మరియు దాని DLLలు) → `OfflineModels\runtime_llama\`
- **Blender** → `C:\Program Files\Blender Foundation\Blender 5.3\blender.exe`
- **FFmpeg / FFprobe** → సిస్టమ్ `PATH` లో లేదా WinGet ఫోల్డర్‌లో
- **ఆఫ్‌లైన్ వాయిస్ (TTS)** → Windows Telugu వాయిస్ ప్యాక్ (లేదా `espeak-ng.exe`)

## 3. USB ద్వారా ఇంటర్నెట్ లేని పీసీలో ఇన్‌స్టాల్ చేయడం
1. `artifacts/offline_v18_0/NexPilot.exe` మరియు `OfflineModels\` ఫోల్డర్‌ను USB లో కాపీ చేయండి.
2. కొత్త Windows ప్రొఫైల్‌లో నెట్ డిస్‌కనెక్ట్ చేసి `NexPilot.exe` ఓపెన్ చేయండి (లాగిన్ అడగదు, `runtime.local.json` ఇందులో ఎంబెడ్ కాదు!).
3. **Settings (`•••`) → OFFLINE LOCAL-ONLY SETUP → Browse** లో మోడల్ ఫోల్డర్ ఎంచుకుని **Verify SHA-256 & Probe (6)** నొక్కండి.

## 4. మోడళ్లు లేకపోయినా వెంటనే పనిచేసేవి
- **క్యాలిక్యులేటర్ / యాప్ ఓపెన్ / విండో కంట్రోల్స్ / వాల్యూమ్ / స్టాప్ (`Ctrl+Alt+F12` లేదా `"ఆపు"`)**
- **ఫోటో ఎడిటింగ్ స్టూడియో** (లేయర్లు, మాస్కులు, షర్ట్ రీకలర్, Telugu DirectWrite టైటిల్, DSLR Bokeh)
- **వీడియో ఎడిటింగ్ స్టూడియో** (FFmpeg 9.1 / FFprobe, 1080p MP4, Telugu టైటిల్స్, మ్యూజిక్ లేకుండా/సైడ్‌చైన్ డకింగ్)
- **Blender 5.3.1** (చెక్క 3-కాళ్ల స్టూల్, వీణ, నది దృశ్యం, టైటిల్ వీడియో, `.blend` + `.glb` ఎక్స్‌పోర్ట్)
- **Windows.Media.Ocr లోకల్ క్లిక్** మరియు లోకల్ `.txt` ఈమెయిల్ డ్రాఫ్ట్ సేవ్.

# NexPilot — YouTube / Tutorial వీడియోల నుండి లోకల్ Blender మోడల్ ట్రైనింగ్ గైడ్

## 1. నిజమైన విధానం (2 దశలు)
1. **దశ A — యాప్‌లోనే స్టోర్ (Local Knowledge Base / RAG — తక్షణం పనిచేస్తుంది):**
   - NexPilot Settings (`•••`) → **BLENDER TUTORIAL MEMORY** లో మీ YouTube ట్యుటోరియల్ లింక్ (captions) లేదా లోకల్ `.srt` / `.vtt` / `.txt` / `.mp4` ఫైళ్లను ఇంపోర్ట్ చేయండి.
   - ఇవన్నీ `%APPDATA%\NexPilot\BlenderKnowledge\knowledge.json` లో **API కీ లేకుండానే** స్టోర్ అయి, మీరు Blender మోడల్ అడిగిన ప్రతిసారీ ఆటోమేటిక్‌గా context గా వెళతాయి.

2. **దశ B — నిజమైన QLoRA Weight Fine-Tuning (భారీ GPU / Colab T4 పై ఒకసారి):**
   - మీ సేవ్ అయిన ట్యుటోరియల్స్ నుండి `blender_training.jsonl` డేటాసెట్ ఎక్స్‌పోర్ట్ చేసుకోండి.
   - ఫ్రీ **Google Colab (T4 GPU)** లేదా `12 GB+ VRAM` ఉన్న NVIDIA పీసీలో కింది స్క్రిప్ట్ రన్ చేయండి:

```bash
python tools/training/train_blender_lora.py \
  --data blender_training.jsonl \
  --model unsloth/Qwen3-4B-bnb-4bit \
  --out ./nexpilot_blender_out
```

   - తయారైన **`.gguf`** ఫైల్‌ను మీ PC లో `%LOCALAPPDATA%\NexPilot\OfflineModels\` లో వేయండి (లేదా `Modelfile` ద్వారా **`ollama create nexpilot-blender -f Modelfile`** రన్ చేయండి).
   - ఆ తర్వాత **ఇంటర్నెట్, API కీ, ప్రాక్సీ ఏవీ లేకుండా** మీ సొంత ట్యుటోరియల్స్‌పై ట్రైన్ అయిన మోడల్ పూర్తిగా NexPilot లోనే నడుస్తుంది!

## 2. గమనిక
- నేరుగా మీ Windows ల్యాప్‌టాప్ లోపలే 4B AI మోడల్ weights ను ట్రైన్ చేయడానికి భారీ GPU VRAM (`12–24 GB+`) అవసరం — కాబట్టి **స్టోరేజ్ & RAG యాప్ లోపలే** ఉంటుంది, **నిజమైన LoRA ట్రైనింగ్** మాత్రం పై స్క్రిప్ట్ ద్వారా GPU/Colab పై సురక్షితంగా జరుగుతుంది.
- కాపీరైట్/అనుమతుల కోసం మీరు స్వయంగా కలిగి ఉన్న/డౌన్‌లోడ్ చేసిన వీడియోలు లేదా సబ్‌టైటిల్స్ మాత్రమే వాడండి.

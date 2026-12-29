# NexPilot (`NEX Pilot`) — Blender Learning Kit Integration (V18.0)

## 1. ప్రైవేట్ డేటాబేస్ & కిట్ స్థానం (Git వెలుపల సురక్షితం)
- **యాప్ రూట్:** `C:\Users\V Chandrika\freefall-win\NexPilot` (branch: `manikanta.dev07`)
- **ప్రైవేట్ కిట్:** `C:\Users\V Chandrika\freefall-win\NEXPilot-Private\NEXPilot-Blender-Kit` (git tracked కాదు — `.gitignore` లో `.private/`, `private_kb/`, `NEXPilot-Private/`, `NEXPilot-Blender-Kit/`, `Blender-Transcripts/`, `*.gguf`, `demo_reviews.jsonl` యాడ్ చేశాము)
- **4 YouTube కోర్సులు (14,286 captions, 1,661 chunks, 31:32:19 runtime):**
  1. `0703e349XsA` — SUMANTH 2122 (`te`) — **3,460** captions / **411** chunks
  2. `JhdVh9d_Vjk` — Lucky Studios (`te`) — **9,093** captions / **1,041** chunks *(35s+ gaps preserved, including 100s gap after `13:54:43`; inferred headings must be verified against words)*
  3. `4wxmKLDhsnQ` — Blender Guru (`en`) — **1,584** captions / **187** chunks
  4. `Py-amDTcrpI` — Phantom Studios (`en`) — **149** captions / **22** chunks *(Part 1 of car series — mainly hood)*

## 2. లోపల జరిగిన కోడ్ మార్పులు
- `src/NexPilot.Core/BlenderKitKnowledgeAdapter.cs`:
  - `knowledge.py` + `assistant_bridge.py` యొక్క పూర్తి C# port (Zero Python startup delay, Zero API key, Offline & Standard builds రెండింటిలోనూ పనిచేస్తుంది).
  - Mode gating: `Explain` (`"ఎలా చేయాలి?"` → సీన్ అస్సలు మార్చదు!), `Clarify`, `Propose`, `Unsupported` (destructive / caption-injection / shell బ్లాక్).
  - Host-side validator (`AcceptProposal`): duplicate JSON key rejection, strict `allowed_tools`, stale `scene_id` rejection, `<= 4200` evidence budget, YouTube links UI లో మాత్రమే (spoken reply లో కాదు!).
  - `IBlenderKnowledgeBackend` + `SupabaseCompatKnowledgeBackend` (existing `public.blender_knowledge` schema కు compatibility adapter).
  - `BlenderDemoReviewStore` (default OFF, auto-train లేదు, path/credential redaction, failures = `diagnostic_failed`).
- `src/NexPilot.Core/BlenderIntentParser.cs`:
  - Telugu/English/Roman Telugu **number-before-label** dimensions parsing (`1.2 మీటర్ల పొడవు, 70 సెంటీమీటర్ల వెడల్పు, 75 సెంటీమీటర్ల ఎత్తు`).
  - Parametric **`table`** (top + 4 legs grounded at `z=0`).
  - **`bottom_to_center`** 3D title animation (`2s @ 24fps` → keyframes **`1` మరియు `49`**, అడగకుండా `ExportMp4=true` పెట్టదు).
- `tools/blender_executor/executor.py`:
  - `build_table`, `bottom_to_center` title animation (`locationKeyframes` + `movieExported` reporting), UTF-8 BOM safe JSON loader (`utf-8-sig`).
- `src/NexPilot.App/AssistantController.cs`:
  - `ExecuteCreateBlenderSceneAsync` లో `Explain` / `Unsupported` host gate + `table` trusted executor routing + AI prompt లో untrusted caption framing.
- `tests/NexPilot.Tests/BlenderKitKnowledgeTests.cs`: Section 7 & host-gate unit tests.
- `.gitignore`: ప్రైవేట్ datasets/transcripts/weights/logs git లోకి వెళ్లకుండా block.

## 3. Supabase స్థితి (సత్యమైన నివేదిక)
- ఈ మెషీన్/షెల్‌లో `NEXPILOT_PROJECT_REF`, `NEXPILOT_ADMIN_URL`, `NEXPILOT_READER_URL` లేవు — కాబట్టి **లైవ్ Supabase Postgres లోకి ఇంకా upload చేయలేదు**.
- ఇప్పటికే ఉన్న `supabase/v15_blender_knowledge.sql` (`public.blender_knowledge`) భద్రంగా ఉంచాము.
- ప్రైవేట్ `nexpilot_kb_v1` schema కోసం: మీ secret manager ద్వారా `NEXPILOT_PROJECT_REF` + `NEXPILOT_ADMIN_URL` + TLS CA ఇచ్చి, మీ backend admin venv లో:
  1. `.\.venv\Scripts\python.exe supabase_kb.py import <PROJECT_REF>`
  2. SQL Editor లో `db/verify.sql` రన్ చేసి counts (`411/3460`, `1041/9093`, `187/1584`, `22/149`) సరిచూడండి.
  3. Non-owner `nexpilot_app_reader` సృష్టించి `db/002_reader.sql` రన్ చేయండి.
  4. Desktop app లో DB password / `service_role` ఎప్పుడూ పెట్టకండి.

## 4. గమనిక (Training vs Retrieval)
- `data/source_model.json` అనేది 4 కోర్సుల మధ్య tie-break చేసే చిన్న Naive Bayes classifier మాత్రమే.
- `1,661` chunks = Retrieval / RAG evidence (ప్రధాన AI మోడల్ weights ను ఇవి fine-tune చేయవు).
- `data/action_examples.jsonl` = 30 original author-generated examples (10 plans × 3 languages).
- రాబోయే QLoRA training కోసం: `BlenderDemoReviewStore` (opt-in, human-reviewed examples మాత్రమే) → Google Colab T4 GPU (`tools/training/train_blender_lora.py`).

## 5. లోకల్ రన్ కమాండ్స్
```powershell
# Private kit baseline check
cd "C:\Users\V Chandrika\freefall-win\NEXPilot-Private\NEXPilot-Blender-Kit"
python supabase_kb.py check
python tests\check.py
python tests\check_bridge.py
python knowledge.py search "కారు బానెట్ ఎలా చేయాలి"
python assistant_bridge.py "జెట్ రెక్కలు ఎలా మోడల్ చేయాలి"
& "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe" --background --factory-startup --disable-autoexec --python-exit-code 1 --python .\blender\check_blender.py
```

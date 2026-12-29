"""Fetch public caption tracks (no video download, no DRM/CAPTCHA bypass) for YouTube tutorial URLs
and export NexPilot BlenderKnowledgeStore JSON + QLoRA JSONL."""

import html
import json
import re
import sys
import urllib.request
import xml.etree.ElementTree as ET
from pathlib import Path

URLS = [
    ("0703e349XsA", "https://www.youtube.com/watch?v=0703e349XsA"),
    ("JhdVh9d_Vjk", "https://www.youtube.com/watch?v=JhdVh9d_Vjk"),
    ("4wxmKLDhsnQ", "https://www.youtube.com/watch?v=4wxmKLDhsnQ"),
    ("Py-amDTcrpI", "https://www.youtube.com/watch?v=Py-amDTcrpI"),
]

HEADERS = {
    "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36",
    "Accept-Language": "en-US,en;q=0.9,te;q=0.8",
}


def fetch_text(url: str) -> str:
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=20) as resp:
        return resp.read().decode("utf-8", errors="replace")


def parse_captions_xml(xml_raw: str):
    root = ET.fromstring(xml_raw)
    segs = []
    for el in root.findall(".//text"):
        txt = html.unescape((el.text or "").replace("\n", " ")).strip()
        txt = re.sub(r"\s+", " ", txt)
        if not txt:
            continue
        start = float(el.attrib.get("start", "0") or "0")
        dur = float(el.attrib.get("dur", "3") or "3")
        segs.append((start, start + dur, txt))
    return segs


def fmt_ts(sec: float) -> str:
    s = int(max(0, sec))
    h, rem = divmod(s, 3600)
    m, ss = divmod(rem, 60)
    return f"{h:02d}:{m:02d}:{ss:02d}" if h else f"{m:02d}:{ss:02d}"


def chunk_segments(segs, target_chars=700):
    chunks = []
    buf = []
    start_ts = None
    end_ts = None
    cur_len = 0
    for st, en, txt in segs:
        if buf and cur_len + len(txt) + 1 > target_chars:
            chunks.append((f"{fmt_ts(start_ts)}-{fmt_ts(end_ts)}", " ".join(buf)))
            buf = []
            start_ts = None
            end_ts = None
            cur_len = 0
        if start_ts is None:
            start_ts = st
        end_ts = en
        buf.append(txt)
        cur_len += len(txt) + 1
    if buf:
        chunks.append((f"{fmt_ts(start_ts)}-{fmt_ts(end_ts)}", " ".join(buf)))
    return chunks


def extract_tags(text: str):
    kws = ["bevel", "subsurf", "subdivision", "extrude", "boolean", "array", "mirror", "solidify",
           "modifier", "geometry node", "shader", "principled", "material", "roughness", "metallic",
           "glass", "water", "wood", "lighting", "light", "camera", "rig", "armature", "keyframe",
           "animation", "sculpt", "uv", "texture", "render", "eevee", "cycles", "vse", "cloth", "hair", "particle"]
    low = text.lower()
    return sorted({k for k in kws if k in low})


def main():
    out_dir = Path(sys.argv[1]) if len(sys.argv) > 1 else Path("./yt_captions_out")
    out_dir.mkdir(parents=True, exist_ok=True)
    results = []
    all_sources = []
    all_chunks = []
    jsonl_rows = []

    for vid, url in URLS:
        entry = {"videoId": vid, "url": url, "ok": False}
        try:
            page = fetch_text(url)
            if "captcha" in page.lower() or "recaptcha" in page.lower() and "captionTracks" not in page:
                entry["error"] = "Blocked by bot check/CAPTCHA"
                results.append(entry)
                continue
            tm = re.search(r"<title>(.*?)</title>", page, re.S | re.I)
            title = html.unescape(tm.group(1).replace(" - YouTube", "")).strip() if tm else vid
            entry["title"] = title

            ct_match = re.search(r'"captionTracks"\s*:\s*(\[.*?\])\s*,\s*"audioTracks"', page, re.S)
            if not ct_match:
                ct_match = re.search(r'"captionTracks"\s*:\s*(\[.*?\])', page, re.S)
            if not ct_match:
                entry["error"] = "No public captionTracks exposed on watch page"
                results.append(entry)
                continue

            tracks = json.loads(ct_match.group(1))
            # Prefer manual English/Telugu/Hindi over auto-generated
            def track_rank(t):
                lc = (t.get("languageCode") or "").lower()
                is_auto = t.get("kind") == "asr"
                pref = 0 if lc.startswith("en") else (1 if lc.startswith("te") else (2 if lc.startswith("hi") else 3))
                return (1 if is_auto else 0, pref)

            tracks.sort(key=track_rank)
            chosen = tracks[0]
            base_url = chosen["baseUrl"]
            lang = chosen.get("languageCode", "en")
            entry["language"] = lang
            entry["isAutoCaption"] = chosen.get("kind") == "asr"

            xml_raw = fetch_text(base_url)
            if not xml_raw.strip():
                entry["error"] = "Empty caption XML returned by YouTube"
                results.append(entry)
                continue

            segs = parse_captions_xml(xml_raw)
            if not segs:
                entry["error"] = "No text elements parsed from caption XML"
                results.append(entry)
                continue

            chunks = chunk_segments(segs)
            entry["ok"] = True
            entry["segmentCount"] = len(segs)
            entry["chunkCount"] = len(chunks)
            entry["sample"] = chunks[0][1][:180] if chunks else ""

            src_id = f"yt-{vid}"
            all_sources.append({
                "Id": src_id,
                "Title": title,
                "SourceKind": "youtube_captions",
                "SourceRef": url,
                "Language": lang,
                "ChunkCount": len(chunks),
                "ImportedAtUtc": "2026-12-29T04:40:00Z",
            })
            for i, (ts, text) in enumerate(chunks, 1):
                tags = extract_tags(text)
                all_chunks.append({
                    "Id": f"{src_id}_{i:03d}",
                    "SourceId": src_id,
                    "SourceTitle": title,
                    "TimestampRange": ts,
                    "Text": text,
                    "Tags": tags,
                })
                jsonl_rows.append({
                    "instruction": f"Explain the Blender workflow step from '{title}' ({ts})"
                                   + (f" focusing on {', '.join(tags[:4])}" if tags else "") + ".",
                    "input": f"Source: {url} | Timestamp: {ts}",
                    "output": text,
                })
        except Exception as ex:
            entry["error"] = str(ex)
        results.append(entry)

    (out_dir / "summary.json").write_text(json.dumps(results, indent=2, ensure_ascii=False), encoding="utf-8")
    if all_sources:
        (out_dir / "knowledge.json").write_text(json.dumps({"Sources": all_sources, "Chunks": all_chunks}, indent=2, ensure_ascii=False), encoding="utf-8")
        with (out_dir / "blender_training.jsonl").open("w", encoding="utf-8") as f:
            for row in jsonl_rows:
                f.write(json.dumps(row, ensure_ascii=False) + "\n")

    print(json.dumps(results, indent=2, ensure_ascii=False))
    print(f"TOTAL_SOURCES={len(all_sources)} TOTAL_CHUNKS={len(all_chunks)} JSONL_ROWS={len(jsonl_rows)}")


if __name__ == "__main__":
    main()

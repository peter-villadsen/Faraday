"""Narration for each scene with ElevenLabs (/with-timestamps), like docs/demo/Generate-Narration.ps1 in
PeviaGraphExplorer: previous/next text and earlier request ids keep the delivery continuous; a fixed seed makes
re-runs reproducible. Writes <id>.mp3 and <id>.json (character timings) into the out folder.

Usage: python -I tts.py <out_dir> [S1 S2 ...]      (key in ELEVENLABS_API_KEY)
"""
import base64, json, os, sys, urllib.request, urllib.error
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from scenes import SCENES

VOICE = "Cw71TnUgpEwuH8uSk6DP"          # "Peters Voice", cloned
MODEL = "eleven_multilingual_v2"
SEED = 20261208

out = sys.argv[1]
wanted = set(sys.argv[2:]) or {s["id"] for s in SCENES}
key = os.environ["ELEVENLABS_API_KEY"]
os.makedirs(out, exist_ok=True)

request_ids = []
for i, scene in enumerate(SCENES):
    body = {
        "text": scene["say"],
        "model_id": MODEL,
        "seed": SEED,
        "voice_settings": {"stability": 0.5, "similarity_boost": 0.8, "style": 0.0, "use_speaker_boost": True, "speed": 1.0},
        "previous_text": " ".join(s["say"] for s in SCENES[:i])[-1000:] or None,
        "next_text": " ".join(s["say"] for s in SCENES[i + 1:])[:1000] or None,
    }
    if request_ids: body["previous_request_ids"] = request_ids[-3:]
    if scene["id"] not in wanted:
        continue
    req = urllib.request.Request(
        f"https://api.elevenlabs.io/v1/text-to-speech/{VOICE}/with-timestamps?output_format=mp3_44100_128",
        data=json.dumps({k: v for k, v in body.items() if v is not None}).encode(),
        headers={"xi-api-key": key, "Content-Type": "application/json"})
    try:
        r = urllib.request.urlopen(req, timeout=120)
    except urllib.error.HTTPError as e:
        sys.exit(f"{scene['id']}: HTTP {e.code}: {e.read().decode(errors='replace')[:500]}")
    with r:
        rid = r.headers.get("request-id")
        data = json.load(r)
    if rid: request_ids.append(rid)
    with open(f"{out}/{scene['id']}.mp3", "wb") as f:
        f.write(base64.b64decode(data["audio_base64"]))
    with open(f"{out}/{scene['id']}.json", "w", encoding="utf-8") as f:
        json.dump(data["alignment"], f)
    end = data["alignment"]["character_end_times_seconds"][-1]
    print(f"{scene['id']}: {end:.1f} s")
